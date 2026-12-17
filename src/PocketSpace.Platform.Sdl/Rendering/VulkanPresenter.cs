using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PocketSpace.Game;
using Brutal;
using Brutal.Numerics;
using Brutal.Pointers.Extensions;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using static Brutal.VulkanApi.Abstractions.VulkanHelpers;

namespace PocketSpace.Platform.Rendering;

/// <summary>
/// Presents a CPU pixel canvas with Vulkan. Each frame the pixels go staging buffer -> low-res
/// canvas image, then either through the <see cref="CrtRenderer"/> post-process (bloom + CRT) or,
/// on the plain path, a NEAREST blit into the swapchain at an integer scale, letterboxed on black.
/// Swapchain/sync handling is adapted from PhysicsSandbox's VulkanContext.
/// </summary>
public sealed unsafe class VulkanPresenter : IDisposable
{
    public const int FramesInFlight = 2;
    public const Api ApiVersion = Api.VERSION_1_1;
    private const ulong NoTimeout = ulong.MaxValue;
    private const ulong AcquireTimeoutNs = 1_000_000_000;

    /// <summary>Set to 1 to enable the Khronos validation layer.</summary>
    public const string ValidationVariable = "POCKETSPACE_VK_VALIDATION";

    /// <summary>
    /// "1" = measure pure GPU work: the CPU waits for each acquired image to be free before submitting, so the
    /// timestamps no longer include the GPU's wait on the acquire semaphore (which otherwise dominates them).
    /// </summary>
    public const string GpuTimingVariable = "POCKETSPACE_GPU_TIMING";

    private VkFence _acquireFence;
    private VkSurfaceTransformFlagsKHR _loggedTransform;

    private static int s_validationMessages;

    private readonly IVulkanSurfaceSource _window;
    private readonly Instance _instance;
    private readonly bool _ownsDevice; // false: a second output on another presenter's instance and device
    private VkSurfaceKHR _surface;
    private readonly VkDebugUtilsMessengerEXT _messenger;
    private VkCommandPool _commandPool;
    private readonly CommandBuffer[] _commandBuffers = new CommandBuffer[FramesInFlight];
    private readonly VkSemaphore[] _imageAvailable = new VkSemaphore[FramesInFlight];
    private readonly VkFence[] _inFlight = new VkFence[FramesInFlight];
    private VkPhysicalDeviceMemoryProperties _memoryProperties;

    private int _canvasWidth;
    private int _canvasHeight;
    private VkImage _canvasImage;
    private VkDeviceMemory _canvasMemory;
    private VkImageView _canvasView;
    private CrtRenderer _crt = null!; // CreateFrameResources

    // GPU timing: two timestamps per frame slot around all of this frame's work
    private VkQueryPool _timestamps;
    private const int QueriesPerSlot = 4; // start, end, after the canvas upload, after the bloom passes (CRT)
    private readonly double[] _splitMs = new double[3];
    private int _splitSamples;
    private float _timestampPeriodNs;
    private readonly bool[] _slotTimed = new bool[FramesInFlight];
    private readonly bool[] _slotCrt = new bool[FramesInFlight];
    private readonly double[] _gpuMsTotal = new double[2];
    private readonly int[] _gpuSamples = new int[2];
    private readonly StagingBuffer[] _staging = new StagingBuffer[FramesInFlight];

    private VkSwapchainKHR _swapchain;
    private VkImage[] _images = [];
    private VkSemaphore[] _renderFinished = [];

    private int _frame;
    private bool _swapchainStale;

    private readonly record struct StagingBuffer(VkBuffer Buffer, VkDeviceMemory Memory, nint Mapped);

    public VulkanPresenter(IVulkanSurfaceSource window, int canvasWidth, int canvasHeight)
        : this(window, canvasWidth, canvasHeight, null) { }

    /// <summary>
    /// A presenter for <paramref name="window"/>; with <paramref name="shared"/>, a second output (the second screen)
    /// that uses that presenter's instance, GPU, device and queue but has its own surface, swapchain, canvas and CRT
    /// targets. Dispose it before <paramref name="shared"/>.
    /// </summary>
    public VulkanPresenter(IVulkanSurfaceSource window, int canvasWidth, int canvasHeight, VulkanPresenter? shared)
    {
        _window = window;
        _canvasWidth = canvasWidth;
        _canvasHeight = canvasHeight;
        _ownsDevice = shared == null;
        if (shared != null)
        {
            _instance = shared._instance;
            PhysicalDevice = shared.PhysicalDevice;
            QueueFamily = shared.QueueFamily;
            DeviceName = shared.DeviceName;
            _memoryProperties = shared._memoryProperties;
            Device = shared.Device;
            GraphicsQueue = shared.GraphicsQueue;
            ValidationEnabled = shared.ValidationEnabled;
            NonBlocking = true;
            _surface = window.CreateSurface(_instance);
            if (!PhysicalDevice.GetSurfaceSupportKHR(QueueFamily, _surface))
            {
                window.DestroySurface(_instance, _surface);
                throw new InvalidOperationException("The second screen can't be presented from this queue.");
            }
            CreateFrameResources();
            return;
        }

        var extensions = new HashSet<string>(window.InstanceExtensions);
        var flags = VkInstanceCreateFlags.None;
        if (OperatingSystem.IsMacOS())
        {
            // MoltenVK is a portability implementation and must be opted into
            extensions.Add(VK.KHR_PORTABILITY_ENUMERATION_EXTENSION_NAME);
            extensions.Add(VK.KHR_GET_PHYSICAL_DEVICE_PROPERTIES_2_EXTENSION_NAME);
            flags |= VkInstanceCreateFlags.EnumeratePortabilityBitKHR;
        }

        var layers = new HashSet<string>();
        if (Environment.GetEnvironmentVariable(ValidationVariable) == "1")
        {
            if (Validation.IsSupported)
            {
                AddValidationLayers(layers);
                extensions.Add(VK.EXT_DEBUG_UTILS_EXTENSION_NAME);
                ValidationEnabled = true;
            }
            else
                HostLog.Write("[Vulkan] Validation requested but the layer is not installed.");
        }

        _instance = Brutal.VulkanApi.Vulkan.CreateInstance(
            new Instance.CreateInfo
            {
                AppInfo = new VkApplicationInfo
                {
                    ApplicationName = "Pocket Space"u8.AsPointer(),
                    EngineName = "Brutal"u8.AsPointer(),
                    ApiVersion = (int)ApiVersion,
                },
                Flags = flags,
                EnabledExtensions = extensions,
                EnabledLayers = layers,
            }
        );
        _surface = window.CreateSurface(_instance);

        if (ValidationEnabled)
            _messenger = _instance.CreateDebugUtilsMessengerEXT(
                new VkDebugUtilsMessengerCreateInfoEXT
                {
                    MessageSeverity =
                        VkDebugUtilsMessageSeverityFlagsEXT.ErrorBitEXT
                        | VkDebugUtilsMessageSeverityFlagsEXT.WarningBitEXT,
                    MessageType =
                        VkDebugUtilsMessageTypeFlagsEXT.GeneralBitEXT
                        | VkDebugUtilsMessageTypeFlagsEXT.ValidationBitEXT
                        | VkDebugUtilsMessageTypeFlagsEXT.PerformanceBitEXT,
                    PfnUserCallback = new PfnVkDebugUtilsMessengerCallbackEXT(&OnValidationMessage),
                },
                null
            );

        SelectPhysicalDevice();
        CreateDevice();
        CreateFrameResources();
    }

    // Command buffers, sync objects, canvas resources, timestamps and the swapchain (each presenter has its own)
    private void CreateFrameResources()
    {
        _commandPool = Device.CreateCommandPool(
            new VkCommandPoolCreateInfo
            {
                QueueFamilyIndex = QueueFamily,
                Flags = VkCommandPoolCreateFlags.ResetCommandBufferBit,
            },
            null
        );
        Device.AllocateCommandBuffers(
            new VkCommandBufferAllocateInfo
            {
                CommandPool = _commandPool,
                Level = VkCommandBufferLevel.Primary,
            },
            _commandBuffers
        );
        for (var i = 0; i < FramesInFlight; i++)
        {
            _imageAvailable[i] = Device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
            _inFlight[i] = Device.CreateFence(
                new VkFenceCreateInfo { Flags = VkFenceCreateFlags.SignaledBit },
                null
            );
        }
        if (Environment.GetEnvironmentVariable(GpuTimingVariable) == "1")
            _acquireFence = Device.CreateFence(new VkFenceCreateInfo(), null);
        _crt = CreateCanvasResources();

        var limits = PhysicalDevice.GetProperties().Limits;
        _timestampPeriodNs = limits.TimestampPeriod;
        Span<VkQueueFamilyProperties> families = stackalloc VkQueueFamilyProperties[64];
        var familyCount = Math.Min(PhysicalDevice.GetQueueFamilyProperties_Count(), families.Length);
        PhysicalDevice.GetQueueFamilyProperties_Write(families[..familyCount]);
        // Timestamps need a nonzero period, valid bits on our queue family, and graphics-queue support
        GpuTimingSupported = _timestampPeriodNs > 0f && QueueFamily < familyCount && families[QueueFamily].TimestampValidBits > 0
            && (bool)limits.TimestampComputeAndGraphics;
        if (GpuTimingSupported)
            _timestamps = Device.CreateQueryPool(
                new VkQueryPoolCreateInfo { QueryType = VkQueryType.Timestamp, QueryCount = FramesInFlight * QueriesPerSlot },
                null
            );

        BuildSwapchain();
    }

    /// <summary>Current canvas size in pixels (see <see cref="ResizeCanvas"/>).</summary>
    public (int Width, int Height) CanvasSize => (_canvasWidth, _canvasHeight);

    /// <summary>
    /// Changes the canvas size (window resize picked a new internal resolution): waits for the GPU, then
    /// recreates the staging buffers, canvas image and the CRT renderer's bloom targets and framebuffers.
    /// </summary>
    /// <summary>PLAY AREA: the canvas sits in what the margins leave of the output (the rest stays black).</summary>
    public PlayArea PlayArea { get; set; }

    public void ResizeCanvas(int width, int height)
    {
        if (width == _canvasWidth && height == _canvasHeight)
            return;
        Device.WaitIdle();
        _crt.Dispose();
        DestroyCanvasResources();
        _canvasWidth = width;
        _canvasHeight = height;
        _crt = CreateCanvasResources();
        if (_images.Length > 0)
            _crt.SetSwapchain(ColorFormat, _images, Extent);
    }

    private CrtRenderer CreateCanvasResources()
    {
        for (var i = 0; i < FramesInFlight; i++)
            _staging[i] = CreateStagingBuffer((ulong)_canvasWidth * (ulong)_canvasHeight * 4);
        (_canvasImage, _canvasMemory) = CreateCanvasImage();
        _canvasView = Device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = _canvasImage,
                ViewType = VkImageViewType._2D,
                Format = VkFormat.R8G8B8A8UNorm,
                SubresourceRange = ColorRange,
            },
            null
        );
        return new CrtRenderer(Device, MemoryType, _canvasView, _canvasWidth, _canvasHeight, FramesInFlight);
    }

    private void DestroyCanvasResources()
    {
        foreach (var staging in _staging)
        {
            Device.UnmapMemory(staging.Memory);
            Device.DestroyBuffer(staging.Buffer, null);
            Device.FreeMemory(staging.Memory, null);
        }
        Device.DestroyImageView(_canvasView, null);
        Device.DestroyImage(_canvasImage, null);
        Device.FreeMemory(_canvasMemory, null);
    }

    public PhysicalDevice PhysicalDevice { get; private set; } = null!;
    public DeviceEx Device { get; private set; } = null!;
    public Queue GraphicsQueue { get; private set; } = null!;
    public int QueueFamily { get; private set; }
    public VkFormat ColorFormat { get; private set; }
    public VkPresentModeKHR PresentMode { get; private set; }
    public VkExtent2D Extent { get; private set; }
    public string DeviceName { get; private set; } = "";
    public bool ValidationEnabled { get; }
    public static int ValidationMessageCount => s_validationMessages;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint OnValidationMessage(
        VkDebugUtilsMessageSeverityFlagsEXT severity,
        VkDebugUtilsMessageTypeFlagsEXT types,
        VkDebugUtilsMessengerCallbackDataEXT* data,
        void* userData
    )
    {
        Interlocked.Increment(ref s_validationMessages);
        var level =
            (severity & VkDebugUtilsMessageSeverityFlagsEXT.ErrorBitEXT) != 0 ? "error" : "warning";
        HostLog.Write($"[Vulkan {level}] {Marshal.PtrToStringUTF8((nint)data->Message)}");
        return 0;
    }

    public void InvalidateSwapchain() => _swapchainStale = true;

    /// <summary>
    /// A second output (second screen): mailbox presentation where the surface offers it and no waiting for a free
    /// swapchain image (the frame is skipped and the caller retries), so it never stalls the main screen's frame.
    /// </summary>
    public bool NonBlocking { get; }

    /// <summary>Of <see cref="LastBlockedMs"/>: the fence wait + acquire, and the queue present.</summary>
    public (double Acquire, double Present) LastBlockedSplit { get; private set; }

    /// <summary>Drops the surface while the window is gone (Android pause). Frames are skipped until <see cref="RecreateSurface"/>.</summary>
    public void ReleaseSurface()
    {
        if (_surface.IsNull())
            return;
        Device.WaitIdle();
        ReleaseSplash();
        DestroySwapchainResources();
        Device.DestroySwapchainKHR(_swapchain, null);
        _swapchain = default;
        _window.DestroySurface(_instance, _surface);
        _surface = default;
    }

    public void RecreateSurface()
    {
        if (!_surface.IsNull())
            return;
        _surface = _window.CreateSurface(_instance);
        if (!PhysicalDevice.GetSurfaceSupportKHR(QueueFamily, _surface))
            throw new InvalidOperationException("The new surface can't be presented from this queue.");
        _swapchainStale = true;
    }

    private void SelectPhysicalDevice()
    {
        Span<VkQueueFamilyProperties> families = stackalloc VkQueueFamilyProperties[64];
        PhysicalDevice? fallback = null;
        var fallbackFamily = 0;

        foreach (var candidate in _instance.PhysicalDevices)
        {
            if (!candidate.SupportsExtension(VK.KHR_SWAPCHAIN_EXTENSION_NAME))
                continue;
            var familyCount = Math.Min(candidate.GetQueueFamilyProperties_Count(), families.Length);
            candidate.GetQueueFamilyProperties_Write(families[..familyCount]);
            for (var i = 0; i < familyCount; i++)
            {
                if ((families[i].QueueFlags & VkQueueFlags.GraphicsBit) == 0)
                    continue;
                if (!candidate.GetSurfaceSupportKHR(i, _surface))
                    continue;
                if (candidate.GetProperties().DeviceType == VkPhysicalDeviceType.DiscreteGpu)
                {
                    Use(candidate, i);
                    return;
                }
                if (fallback == null)
                {
                    fallback = candidate;
                    fallbackFamily = i;
                }
                break;
            }
        }

        if (fallback == null)
            throw new InvalidOperationException("No GPU can both render and present to this window.");
        Use(fallback, fallbackFamily);

        void Use(PhysicalDevice device, int family)
        {
            PhysicalDevice = device;
            QueueFamily = family;
            var properties = device.GetProperties();
            DeviceName = Marshal.PtrToStringUTF8((nint)properties.DeviceName) ?? "?";
            _memoryProperties = device.GetMemoryProperties();
        }
    }

    private void CreateDevice()
    {
        var priority = 1.0f;
        var queueCreateInfo = new VkDeviceQueueCreateInfo
        {
            QueueFamilyIndex = QueueFamily,
            QueueCount = 1,
            QueuePriorities = &priority,
        };
        var deviceExtensions = new HashSet<string>();
        AddSwapchainExtensions(deviceExtensions);
        AddMandatoryIfSupportedDeviceExtensions(deviceExtensions, PhysicalDevice);
        Device = PhysicalDevice.CreateDevice(
            new DeviceEx.CreateInfo { Extensions = deviceExtensions, QueueCreateInfos = [queueCreateInfo] }
        );
        GraphicsQueue = Device.GetQueue(QueueFamily, 0);
    }

    private int MemoryType(VkMemoryPropertyFlags properties, int typeBits)
    {
        for (var index = 0; index < _memoryProperties.MemoryTypeCount; index++)
            if (
                (_memoryProperties.MemoryTypes[index].PropertyFlags & properties) == properties
                && (typeBits & (1 << index)) != 0
            )
                return index;
        throw new InvalidOperationException($"No memory type has {properties}.");
    }

    private StagingBuffer CreateStagingBuffer(ulong size, VkBufferUsageFlags usage = VkBufferUsageFlags.TransferSrcBit)
    {
        var buffer = Device.CreateBuffer(
            new VkBufferCreateInfo
            {
                Size = (ByteSize64)size,
                Usage = usage,
                SharingMode = VkSharingMode.Exclusive,
            },
            null
        );
        var requirements = Device.GetBufferMemoryRequirements(buffer);
        var memory = Device.AllocateMemory(
            new VkMemoryAllocateInfo
            {
                AllocationSize = requirements.Size,
                MemoryTypeIndex = MemoryType(
                    VkMemoryPropertyFlags.HostVisibleBit | VkMemoryPropertyFlags.HostCoherentBit,
                    requirements.MemoryTypeBits
                ),
            },
            null
        );
        Device.BindBufferMemory(buffer, memory, ByteSize.Zero);
        var mapped = (nint)(void*)Device.MapMemory(new MapInfo(memory));
        return new StagingBuffer(buffer, memory, mapped);
    }

    private (VkImage, VkDeviceMemory) CreateCanvasImage()
    {
        const VkFormat format = VkFormat.R8G8B8A8UNorm;
        var features = PhysicalDevice.GetFormatProperties(format).OptimalTilingFeatures;
        if ((features & VkFormatFeatureFlags.BlitSrcBit) == 0)
            throw new InvalidOperationException("R8G8B8A8_UNORM can't be a blit source on this GPU.");

        var image = Device.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = format,
                Extent = new VkExtent3D(_canvasWidth, _canvasHeight, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.TransferSrcBit | VkImageUsageFlags.SampledBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            null
        );
        var requirements = Device.GetImageMemoryRequirements(image);
        var memory = Device.AllocateMemory(
            new VkMemoryAllocateInfo
            {
                AllocationSize = requirements.Size,
                MemoryTypeIndex = MemoryType(VkMemoryPropertyFlags.DeviceLocalBit, requirements.MemoryTypeBits),
            },
            null
        );
        Device.BindImageMemory(image, memory, ByteSize.Zero);
        return (image, memory);
    }

    private void BuildSwapchain()
    {
        var capabilities = PhysicalDevice.GetSurfaceCapabilitiesKHR(_surface);
        if ((capabilities.SupportedUsageFlags & VkImageUsageFlags.TransferDstBit) == 0)
            throw new InvalidOperationException("The swapchain can't be a transfer destination on this GPU.");
        OutputCaptureSupported = (capabilities.SupportedUsageFlags & VkImageUsageFlags.TransferSrcBit) != 0;

        var formatCount = PhysicalDevice.GetSurfaceFormatsKHR_Count(_surface);
        Span<VkSurfaceFormatKHR> formats = stackalloc VkSurfaceFormatKHR[formatCount];
        PhysicalDevice.GetSurfaceFormatsKHR_Write(_surface, formats);
        var surfaceFormat = formats[0];
        foreach (var candidate in formats)
            if (
                candidate.Format is VkFormat.B8G8R8A8UNorm or VkFormat.R8G8B8A8UNorm
                && candidate.ColorSpace == VkColorSpaceKHR.SRGBNonlinearKHR
            )
            {
                surfaceFormat = candidate;
                break;
            }
        ColorFormat = surfaceFormat.Format;
        if ((PhysicalDevice.GetFormatProperties(ColorFormat).OptimalTilingFeatures & VkFormatFeatureFlags.BlitDstBit) == 0)
            throw new InvalidOperationException($"{ColorFormat} can't be a blit destination on this GPU.");

        PresentMode = VkPresentModeKHR.FifoKHR;
        if (NonBlocking)
        {
            var modeCount = PhysicalDevice.GetSurfacePresentModesKHR_Count(_surface);
            Span<VkPresentModeKHR> modes = stackalloc VkPresentModeKHR[modeCount];
            PhysicalDevice.GetSurfacePresentModesKHR_Write(_surface, modes);
            if (modes.Contains(VkPresentModeKHR.MailboxKHR))
                PresentMode = VkPresentModeKHR.MailboxKHR;
            HostLog.Write($"[Vulkan] second output present mode {PresentMode} (of {string.Join(", ", modes.ToArray())})");
        }

        var extent = capabilities.CurrentExtent;
        if (extent.Width == -1)
            extent = _window.PixelSize;
        Extent = extent;

        var imageCount = capabilities.MinImageCount + 1;
        if (capabilities.MaxImageCount > 0 && imageCount > capabilities.MaxImageCount)
            imageCount = capabilities.MaxImageCount;

        var preTransform =
            (capabilities.SupportedTransforms & VkSurfaceTransformFlagsKHR.IdentityBitKHR) != 0
                ? VkSurfaceTransformFlagsKHR.IdentityBitKHR
                : capabilities.CurrentTransform;
        if (capabilities.CurrentTransform != _loggedTransform)
        {
            // Non-identity means the compositor rotates every frame for us (Android, rotated displays)
            _loggedTransform = capabilities.CurrentTransform;
            HostLog.Write($"[Vulkan] surface transform {capabilities.CurrentTransform}, swapchain {preTransform}");
        }

        var compositeAlpha = VkCompositeAlphaFlagsKHR.OpaqueBitKHR;
        foreach (
            var candidate in (ReadOnlySpan<VkCompositeAlphaFlagsKHR>)
                [
                    VkCompositeAlphaFlagsKHR.OpaqueBitKHR,
                    VkCompositeAlphaFlagsKHR.InheritBitKHR,
                    VkCompositeAlphaFlagsKHR.PreMultipliedBitKHR,
                    VkCompositeAlphaFlagsKHR.PostMultipliedBitKHR,
                ]
        )
            if ((capabilities.SupportedCompositeAlpha & candidate) != 0)
            {
                compositeAlpha = candidate;
                break;
            }

        var oldSwapchain = _swapchain;
        _swapchain = Device.CreateSwapchainKHR(
            new VkSwapchainCreateInfoKHR
            {
                Surface = _surface,
                MinImageCount = imageCount,
                ImageFormat = surfaceFormat.Format,
                ImageColorSpace = surfaceFormat.ColorSpace,
                ImageExtent = Extent,
                ImageArrayLayers = 1,
                ImageUsage = VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.ColorAttachmentBit
                    | (OutputCaptureSupported ? VkImageUsageFlags.TransferSrcBit : 0),
                ImageSharingMode = VkSharingMode.Exclusive,
                PreTransform = preTransform,
                CompositeAlpha = compositeAlpha,
                PresentMode = PresentMode,
                Clipped = true,
                OldSwapchain = oldSwapchain,
            },
            null
        );
        if (!oldSwapchain.IsNull())
            Device.DestroySwapchainKHR(oldSwapchain, null);

        var count = Device.GetSwapchainImagesKHR_Count(_swapchain);
        _images = new VkImage[count];
        Device.GetSwapchainImagesKHR_Write(_swapchain, _images);
        _renderFinished = new VkSemaphore[count];
        for (var i = 0; i < count; i++)
            _renderFinished[i] = Device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
        _crt.SetSwapchain(ColorFormat, _images, Extent);
        _swapchainStale = false;
    }

    /// <summary>Average GPU time per frame (ms) for the CRT or plain path, or null if never measured.</summary>
    public double? AverageGpuMs(bool crt) =>
        _gpuSamples[crt ? 1 : 0] > 0 ? _gpuMsTotal[crt ? 1 : 0] / _gpuSamples[crt ? 1 : 0] : null;

    /// <summary>GPU timestamps work on this device (else <see cref="LastGpuMs"/> stays null).</summary>
    public bool GpuTimingSupported { get; private set; }

    /// <summary>GPU time of the most recently completed frame (ms), from timestamps; null if unsupported or not yet measured.</summary>
    public double? LastGpuMs { get; private set; }

    /// <summary>
    /// Milliseconds the last <see cref="Present"/> spent blocked (fence wait, swapchain acquire, queue present), so
    /// the host can subtract it and get the frame's real CPU work.
    /// </summary>
    public double LastBlockedMs { get; private set; }

    /// <summary>Running GPU totals for the CRT or plain path; the host diffs them for windowed averages.</summary>
    public (double TotalMs, int Samples) GpuTotals(bool crt) => (_gpuMsTotal[crt ? 1 : 0], _gpuSamples[crt ? 1 : 0]);

    private void ReadTimestamps(int slot)
    {
        if (_timestamps.IsNull() || !_slotTimed[slot])
            return;
        Span<ulong> ticks = stackalloc ulong[QueriesPerSlot];
        var result = Device.GetQueryPoolResults(
            _timestamps,
            slot * QueriesPerSlot,
            QueriesPerSlot,
            MemoryMarshal.AsBytes(ticks),
            (ByteSize64)(ulong)sizeof(ulong),
            VkQueryResultFlags._64Bit
        );
        if (result != VkResult.Success || ticks[1] < ticks[0])
            return;
        var mode = _slotCrt[slot] ? 1 : 0;
        var ms = (ticks[1] - ticks[0]) * _timestampPeriodNs / 1e6;
        LastGpuMs = ms;
        _gpuMsTotal[mode] += ms;
        _gpuSamples[mode]++;
        if (_slotCrt[slot] && ticks[2] >= ticks[0] && ticks[3] >= ticks[2] && ticks[1] >= ticks[3])
        {
            _splitMs[0] += (ticks[2] - ticks[0]) * _timestampPeriodNs / 1e6;
            _splitMs[1] += (ticks[3] - ticks[2]) * _timestampPeriodNs / 1e6;
            _splitMs[2] += (ticks[1] - ticks[3]) * _timestampPeriodNs / 1e6;
            _splitSamples++;
        }
    }

    /// <summary>CRT GPU time split (upload / bloom / composite ms) since the last call; null if none.</summary>
    public string? TakeCrtSplit()
    {
        if (_splitSamples == 0)
            return null;
        var text = $"upload {_splitMs[0] / _splitSamples:F2} / bloom {_splitMs[1] / _splitSamples:F2} / composite {_splitMs[2] / _splitSamples:F2}";
        Array.Clear(_splitMs);
        _splitSamples = 0;
        return text;
    }

    /// <summary>
    /// Uploads and presents one frame, through the CRT post-process when <paramref name="crt"/> is
    /// given (with <paramref name="shockwaves"/> warping it), else the plain nearest-neighbour blit (no warp). Returns false when nothing was presented
    /// (minimised, no surface, swapchain being rebuilt) so the caller can idle. <paramref name="shake"/> offsets the
    /// whole image in canvas pixels (screen shake): sub-pixel inside the fixed CRT tube, whole output pixels in plain mode.
    /// </summary>
    public bool Present(ReadOnlySpan<uint> pixels, CrtSettings? crt = null, ShockwaveBuffer? shockwaves = null, System.Numerics.Vector2 shake = default)
    {
        if (!TryBeginFrame(out var slot, out var imageIndex))
            return false;

        // The slot's fence has signalled, so its staging buffer is free to overwrite
        var staging = _staging[slot];
        pixels[..(_canvasWidth * _canvasHeight)].CopyTo(new Span<uint>((void*)staging.Mapped, _canvasWidth * _canvasHeight));

        var cb = _commandBuffers[slot];
        cb.Reset(0);
        cb.Begin(new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit });

        var swapImage = _images[imageIndex];
        var useCrt = crt != null;
        if (!_timestamps.IsNull())
        {
            cb.ResetQueryPool(_timestamps, slot * QueriesPerSlot, QueriesPerSlot);
            cb.WriteTimestamp(VkPipelineStageFlags.TopOfPipeBit, _timestamps, slot * QueriesPerSlot);
        }

        // Canvas: (previous frame's blit/shader read) -> transfer dst -> copy
        Barrier(cb, _canvasImage, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal,
            VkAccessFlags.None, VkAccessFlags.TransferWriteBit,
            VkPipelineStageFlags.TransferBit | VkPipelineStageFlags.FragmentShaderBit, VkPipelineStageFlags.TransferBit);
        cb.CopyBufferToImage(
            staging.Buffer,
            _canvasImage,
            VkImageLayout.TransferDstOptimal,
            [
                new VkBufferImageCopy
                {
                    ImageSubresource = ColorLayers,
                    ImageOffset = new VkOffset3D(0, 0, 0),
                    ImageExtent = new VkExtent3D(_canvasWidth, _canvasHeight, 1),
                },
            ]
        );
        if (useCrt)
        {
            Barrier(cb, _canvasImage, VkImageLayout.TransferDstOptimal, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags.TransferWriteBit, VkAccessFlags.ShaderReadBit,
                VkPipelineStageFlags.TransferBit, VkPipelineStageFlags.FragmentShaderBit);
            var crtBox = Letterbox.Fit(Extent.Width, Extent.Height, _canvasWidth, _canvasHeight, PlayMargins.For(PlayArea, Extent.Width, Extent.Height));
            if (!_timestamps.IsNull())
                cb.WriteTimestamp(VkPipelineStageFlags.TransferBit, _timestamps, slot * QueriesPerSlot + 2);
            _crt.Record(cb, slot, imageIndex, Extent, crtBox, crt!, shockwaves, shake, _timestamps, slot * QueriesPerSlot + 3);
        }
        else
        {
            RecordBlit(cb, swapImage, shake);
            if (!_timestamps.IsNull()) // the split queries are CRT-only, but every query of the slot must be written
            {
                cb.WriteTimestamp(VkPipelineStageFlags.BottomOfPipeBit, _timestamps, slot * QueriesPerSlot + 2);
                cb.WriteTimestamp(VkPipelineStageFlags.BottomOfPipeBit, _timestamps, slot * QueriesPerSlot + 3);
            }
        }
        var capturePath = _outputCapturePath;
        _outputCapturePath = null;
        if (capturePath != null && OutputCaptureSupported)
            RecordOutputReadback(cb, swapImage, useCrt);
        else
            capturePath = null;

        if (!_timestamps.IsNull())
        {
            cb.WriteTimestamp(VkPipelineStageFlags.BottomOfPipeBit, _timestamps, slot * QueriesPerSlot + 1);
            _slotTimed[slot] = true;
            _slotCrt[slot] = useCrt;
        }
        cb.End();

        return SubmitFrame(cb, slot, imageIndex, useCrt ? VkPipelineStageFlags.ColorAttachmentOutputBit : VkPipelineStageFlags.TransferBit, capturePath);
    }

    private bool SubmitFrame(CommandBuffer cb, int slot, int imageIndex, VkPipelineStageFlags waitStage, string? capturePath)
    {
        var submitFrom = System.Diagnostics.Stopwatch.GetTimestamp();
        GraphicsQueue.Submit(
            [_imageAvailable[slot]],
            [waitStage],
            [cb],
            [_renderFinished[imageIndex]],
            _inFlight[slot]
        );
        // MoltenVK defers the real acquire (waiting for the next CAMetalDrawable, i.e. vsync) into the submit that
        // waits on the acquire semaphore, so there the submit's time is swapchain blocking, not work
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            LastBlockedMs += System.Diagnostics.Stopwatch.GetElapsedTime(submitFrom).TotalMilliseconds;
        if (capturePath != null)
            SaveOutputCapture(capturePath);
        return PresentImage(imageIndex);
    }

    // Waits for the slot's fence and acquires the next swapchain image; false when nothing can be presented now
    private bool TryBeginFrame(out int slot, out int imageIndex)
    {
        LastBlockedMs = 0;
        slot = _frame % FramesInFlight;
        imageIndex = 0;
        if (_surface.IsNull())
            return false;

        VkResult acquire;
        try
        {
            if (_swapchainStale && !RecreateSwapchain())
                return false;
            var blockedFrom = System.Diagnostics.Stopwatch.GetTimestamp();
            Device.WaitForFences([_inFlight[slot]], true, NoTimeout);
            acquire = Device.AcquireNextImageKHR(
                _swapchain,
                NonBlocking ? 0UL : AcquireTimeoutNs,
                _imageAvailable[slot],
                _acquireFence,
                out imageIndex
            );
            if (!_acquireFence.IsNull() && acquire is VkResult.Success or VkResult.SuboptimalKHR)
            {
                Device.WaitForFences([_acquireFence], true, NoTimeout);
                Device.ResetFences([_acquireFence]);
            }
            LastBlockedMs = System.Diagnostics.Stopwatch.GetElapsedTime(blockedFrom).TotalMilliseconds;
            LastBlockedSplit = (LastBlockedMs, 0);
        }
        catch (VkResultError e) when (IsSwapchainGone(e))
        {
            _swapchainStale = true;
            return false;
        }
        if (acquire is VkResult.Timeout or VkResult.NotReady)
            return false;
        if (acquire is not (VkResult.Success or VkResult.SuboptimalKHR))
            throw new InvalidOperationException("vkAcquireNextImageKHR failed: " + acquire);
        Device.ResetFences([_inFlight[slot]]);
        ReadTimestamps(slot); // the fence wait above means this slot's queries are done
        return true;
    }

    // ---------------------------------------------------------------- startup splash

    private VkImage _splashImage;
    private VkDeviceMemory _splashMemory;
    private readonly StagingBuffer[] _splashStaging = new StagingBuffer[FramesInFlight];
    private int _splashWidth;
    private int _splashHeight;

    /// <summary>
    /// Shows <paramref name="pixels"/> (w x h, opaque, 0xAABBGGRR) centred on black at exactly one image pixel per
    /// output pixel: a copy and an unscaled nearest blit, bypassing the canvas and the CRT post-process, so the splash
    /// logo reaches the screen unaltered. Clipped (centred) if the image is larger than the output. Returns false when
    /// nothing was presented. <see cref="ReleaseSplash"/> frees its resources afterwards.
    /// </summary>
    public bool PresentSplash(ReadOnlySpan<uint> pixels, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return false;
        if (width != _splashWidth || height != _splashHeight)
        {
            ReleaseSplash();
            CreateSplashResources(width, height);
        }
        if (!TryBeginFrame(out var slot, out var imageIndex))
            return false;
        _slotTimed[slot] = false; // no timestamps on splash frames
        var staging = _splashStaging[slot];
        pixels[..(width * height)].CopyTo(new Span<uint>((void*)staging.Mapped, width * height));

        var cb = _commandBuffers[slot];
        cb.Reset(0);
        cb.Begin(new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit });
        var swapImage = _images[imageIndex];

        Barrier(cb, _splashImage, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal,
            VkAccessFlags.None, VkAccessFlags.TransferWriteBit);
        cb.CopyBufferToImage(
            staging.Buffer,
            _splashImage,
            VkImageLayout.TransferDstOptimal,
            [
                new VkBufferImageCopy
                {
                    ImageSubresource = ColorLayers,
                    ImageOffset = new VkOffset3D(0, 0, 0),
                    ImageExtent = new VkExtent3D(width, height, 1),
                },
            ]
        );
        Barrier(cb, _splashImage, VkImageLayout.TransferDstOptimal, VkImageLayout.TransferSrcOptimal,
            VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferReadBit);

        Barrier(cb, swapImage, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal,
            VkAccessFlags.None, VkAccessFlags.TransferWriteBit);
        var clear = new VkClearColorValue { Float32 = new float4(0f, 0f, 0f, 1f) };
        cb.ClearColorImage(swapImage, VkImageLayout.TransferDstOptimal, &clear, [ColorRange]);
        Barrier(cb, swapImage, VkImageLayout.TransferDstOptimal, VkImageLayout.TransferDstOptimal,
            VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferWriteBit);

        // Same size on both sides, so the blit is a straight pixel copy
        int w = Math.Min(width, Extent.Width), h = Math.Min(height, Extent.Height);
        int srcX = (width - w) / 2, srcY = (height - h) / 2;
        int dstX = (Extent.Width - w) / 2, dstY = (Extent.Height - h) / 2;
        var blit = new VkImageBlit { SrcSubresource = ColorLayers, DstSubresource = ColorLayers };
        blit.SrcOffsets[0] = new VkOffset3D(srcX, srcY, 0);
        blit.SrcOffsets[1] = new VkOffset3D(srcX + w, srcY + h, 1);
        blit.DstOffsets[0] = new VkOffset3D(dstX, dstY, 0);
        blit.DstOffsets[1] = new VkOffset3D(dstX + w, dstY + h, 1);
        cb.BlitImage(_splashImage, VkImageLayout.TransferSrcOptimal, swapImage, VkImageLayout.TransferDstOptimal, [blit], VkFilter.Nearest);
        cb.PipelineBarrier(
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.BottomOfPipeBit,
            0,
            null,
            null,
            [ImageBarrier(swapImage, VkImageLayout.TransferDstOptimal, VkImageLayout.PresentSrcKHR,
                VkAccessFlags.TransferWriteBit, VkAccessFlags.None)]
        );

        var capturePath = _outputCapturePath;
        _outputCapturePath = null;
        if (capturePath != null && OutputCaptureSupported)
            RecordOutputReadback(cb, swapImage, afterCrt: false);
        else
            capturePath = null;
        cb.End();
        return SubmitFrame(cb, slot, imageIndex, VkPipelineStageFlags.TransferBit, capturePath);
    }

    /// <summary>Frees the splash image and buffers (waits for the GPU).</summary>
    public void ReleaseSplash()
    {
        if (_splashImage.IsNull())
            return;
        Device.WaitIdle();
        foreach (var staging in _splashStaging)
        {
            Device.UnmapMemory(staging.Memory);
            Device.DestroyBuffer(staging.Buffer, null);
            Device.FreeMemory(staging.Memory, null);
        }
        Device.DestroyImage(_splashImage, null);
        Device.FreeMemory(_splashMemory, null);
        _splashImage = default;
        _splashWidth = _splashHeight = 0;
    }

    private void CreateSplashResources(int width, int height)
    {
        Device.WaitIdle();
        for (var i = 0; i < FramesInFlight; i++)
            _splashStaging[i] = CreateStagingBuffer((ulong)width * (ulong)height * 4);
        _splashImage = Device.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = VkFormat.R8G8B8A8UNorm,
                Extent = new VkExtent3D(width, height, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.TransferSrcBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            null
        );
        var requirements = Device.GetImageMemoryRequirements(_splashImage);
        _splashMemory = Device.AllocateMemory(
            new VkMemoryAllocateInfo
            {
                AllocationSize = requirements.Size,
                MemoryTypeIndex = MemoryType(VkMemoryPropertyFlags.DeviceLocalBit, requirements.MemoryTypeBits),
            },
            null
        );
        Device.BindImageMemory(_splashImage, _splashMemory, ByteSize.Zero);
        _splashWidth = width;
        _splashHeight = height;
    }

    /// <summary>True when the swapchain can be read back (see <see cref="RequestOutputCapture"/>).</summary>
    public bool OutputCaptureSupported { get; private set; }

    private string? _outputCapturePath;
    private StagingBuffer? _readback;
    private ulong _readbackSize;

    /// <summary>Saves the next presented frame (after the CRT pass, at output resolution) as a PNG. Debug only: stalls.</summary>
    public void RequestOutputCapture(string path) => _outputCapturePath = path;

    private void RecordOutputReadback(CommandBuffer cb, VkImage swapImage, bool afterCrt)
    {
        var size = (ulong)Extent.Width * (ulong)Extent.Height * 4;
        if (_readback is not { } rb || _readbackSize != size)
        {
            DestroyReadback();
            _readback = CreateStagingBuffer(size, VkBufferUsageFlags.TransferDstBit);
            _readbackSize = size;
        }
        cb.PipelineBarrier(
            afterCrt ? VkPipelineStageFlags.ColorAttachmentOutputBit : VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.TransferBit,
            0,
            null,
            null,
            [ImageBarrier(swapImage, VkImageLayout.PresentSrcKHR, VkImageLayout.TransferSrcOptimal,
                afterCrt ? VkAccessFlags.ColorAttachmentWriteBit : VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferReadBit)]
        );
        cb.CopyImageToBuffer(
            swapImage,
            VkImageLayout.TransferSrcOptimal,
            _readback!.Value.Buffer,
            [
                new VkBufferImageCopy
                {
                    ImageSubresource = ColorLayers,
                    ImageOffset = new VkOffset3D(0, 0, 0),
                    ImageExtent = new VkExtent3D(Extent.Width, Extent.Height, 1),
                },
            ]
        );
        cb.PipelineBarrier(
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.BottomOfPipeBit,
            0,
            null,
            null,
            [ImageBarrier(swapImage, VkImageLayout.TransferSrcOptimal, VkImageLayout.PresentSrcKHR,
                VkAccessFlags.TransferReadBit, VkAccessFlags.None)]
        );
    }

    private void SaveOutputCapture(string path)
    {
        Device.WaitIdle();
        int w = Extent.Width, h = Extent.Height;
        var src = new ReadOnlySpan<uint>((void*)_readback!.Value.Mapped, w * h);
        var pixels = new uint[w * h];
        var bgra = ColorFormat is VkFormat.B8G8R8A8UNorm or VkFormat.B8G8R8A8SRGB;
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = src[i];
            pixels[i] = bgra ? (p & 0xFF00FF00u) | ((p >> 16) & 0xFFu) | ((p & 0xFFu) << 16) : p; // -> 0xAABBGGRR
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, Platform.CanvasCapture.EncodePng(w, h, pixels));
    }

    private void DestroyReadback()
    {
        if (_readback is not { } rb)
            return;
        Device.UnmapMemory(rb.Memory);
        Device.DestroyBuffer(rb.Buffer, null);
        Device.FreeMemory(rb.Memory, null);
        _readback = null;
    }

    // Plain path: clear the swapchain image to black, then integer-scaled nearest-neighbour blit
    private void RecordBlit(CommandBuffer cb, VkImage swapImage, System.Numerics.Vector2 shake)
    {
        Barrier(cb, _canvasImage, VkImageLayout.TransferDstOptimal, VkImageLayout.TransferSrcOptimal,
            VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferReadBit);

        // Swapchain image: clear to black when there are letterbox bars (a full-screen write, so skipped when the
        // canvas covers the whole image), then nearest-neighbour blit the canvas
        Barrier(cb, swapImage, VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal,
            VkAccessFlags.None, VkAccessFlags.TransferWriteBit);
        var box = Letterbox.Fit(Extent.Width, Extent.Height, _canvasWidth, _canvasHeight, PlayMargins.For(PlayArea, Extent.Width, Extent.Height));
        // Screen shake: shift the blit by whole output pixels, cropping whole canvas pixels that would leave the image
        var scale = Math.Max(1, box.Width / Math.Max(1, _canvasWidth));
        var (srcX0, srcX1, dstX0, dstX1) = ShakeSpan(box.X, _canvasWidth, scale, (int)MathF.Round(shake.X * scale), Extent.Width);
        var (srcY0, srcY1, dstY0, dstY1) = ShakeSpan(box.Y, _canvasHeight, scale, (int)MathF.Round(shake.Y * scale), Extent.Height);
        if (box.Width < Extent.Width || box.Height < Extent.Height || dstX0 != box.X || dstY0 != box.Y || srcX0 != 0 || srcY0 != 0)
        {
            var clear = new VkClearColorValue { Float32 = new float4(0f, 0f, 0f, 1f) };
            cb.ClearColorImage(swapImage, VkImageLayout.TransferDstOptimal, &clear, [ColorRange]);
            Barrier(cb, swapImage, VkImageLayout.TransferDstOptimal, VkImageLayout.TransferDstOptimal,
                VkAccessFlags.TransferWriteBit, VkAccessFlags.TransferWriteBit);
        }

        var blit = new VkImageBlit { SrcSubresource = ColorLayers, DstSubresource = ColorLayers };
        blit.SrcOffsets[0] = new VkOffset3D(srcX0, srcY0, 0);
        blit.SrcOffsets[1] = new VkOffset3D(srcX1, srcY1, 1);
        blit.DstOffsets[0] = new VkOffset3D(dstX0, dstY0, 0);
        blit.DstOffsets[1] = new VkOffset3D(dstX1, dstY1, 1);
        cb.BlitImage(
            _canvasImage,
            VkImageLayout.TransferSrcOptimal,
            swapImage,
            VkImageLayout.TransferDstOptimal,
            [blit],
            VkFilter.Nearest
        );

        cb.PipelineBarrier(
            VkPipelineStageFlags.TransferBit,
            VkPipelineStageFlags.BottomOfPipeBit,
            0,
            null,
            null,
            [ImageBarrier(swapImage, VkImageLayout.TransferDstOptimal, VkImageLayout.PresentSrcKHR,
                VkAccessFlags.TransferWriteBit, VkAccessFlags.None)]
        );
    }

    // One axis of the shaken blit: the canvas span [0, size) placed at start + offset at `scale` output px per canvas px,
    // cropped (in whole canvas pixels) to the image [0, limit)
    private static (int Src0, int Src1, int Dst0, int Dst1) ShakeSpan(int start, int size, int scale, int offset, int limit)
    {
        var dst0 = start + offset;
        var dst1 = dst0 + size * scale;
        var src0 = 0;
        var src1 = size;
        if (dst0 < 0)
        {
            var crop = (-dst0 + scale - 1) / scale;
            src0 += crop;
            dst0 += crop * scale;
        }
        if (dst1 > limit)
        {
            var crop = (dst1 - limit + scale - 1) / scale;
            src1 -= crop;
            dst1 -= crop * scale;
        }
        return (src0, Math.Max(src0 + 1, src1), dst0, Math.Max(dst0 + scale, dst1));
    }

    private bool PresentImage(int imageIndex)
    {
        var waitSemaphore = _renderFinished[imageIndex];
        var swapchain = _swapchain;
        var presentIndex = imageIndex;
        _frame++;
        var blockedFrom = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var present = GraphicsQueue.PresentKHR(
                new VkPresentInfoKHR
                {
                    WaitSemaphoreCount = 1,
                    WaitSemaphores = &waitSemaphore,
                    SwapchainCount = 1,
                    Swapchains = &swapchain,
                    ImageIndices = &presentIndex,
                }
            );
            if (present is not (VkResult.Success or VkResult.SuboptimalKHR))
                throw new InvalidOperationException("vkQueuePresentKHR failed: " + present);
        }
        catch (VkResultError e) when (IsSwapchainGone(e))
        {
            _swapchainStale = true;
        }
        var presentMs = System.Diagnostics.Stopwatch.GetElapsedTime(blockedFrom).TotalMilliseconds;
        LastBlockedMs += presentMs;
        LastBlockedSplit = (LastBlockedSplit.Acquire, presentMs);
        return true;
    }

    private static VkImageSubresourceLayers ColorLayers =>
        new() { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = 0, BaseArrayLayer = 0, LayerCount = 1 };

    private static VkImageSubresourceRange ColorRange =>
        new() { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };

    private static VkImageMemoryBarrier ImageBarrier(
        VkImage image, VkImageLayout from, VkImageLayout to, VkAccessFlags srcAccess, VkAccessFlags dstAccess) =>
        new()
        {
            SrcAccessMask = srcAccess,
            DstAccessMask = dstAccess,
            OldLayout = from,
            NewLayout = to,
            SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
            DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
            Image = image,
            SubresourceRange = ColorRange,
        };

    // Defaults to transfer -> transfer, which also chains with the acquire semaphore (waits at transfer on the plain path)
    private static void Barrier(
        CommandBuffer cb, VkImage image, VkImageLayout from, VkImageLayout to, VkAccessFlags srcAccess, VkAccessFlags dstAccess,
        VkPipelineStageFlags srcStage = VkPipelineStageFlags.TransferBit,
        VkPipelineStageFlags dstStage = VkPipelineStageFlags.TransferBit) =>
        cb.PipelineBarrier(
            srcStage,
            dstStage,
            0,
            null,
            null,
            [ImageBarrier(image, from, to, srcAccess, dstAccess)]
        );

    private static bool IsSwapchainGone(VkResultError e) =>
        e.Result is VkResult.ErrorOutOfDateKHR or VkResult.ErrorSurfaceLostKHR;

    private bool RecreateSwapchain()
    {
        var live = PhysicalDevice.GetSurfaceCapabilitiesKHR(_surface).CurrentExtent;
        if (live.Width == 0 || live.Height == 0)
            return false;
        Device.WaitIdle();
        DestroySwapchainResources();
        BuildSwapchain();
        return true;
    }

    private void DestroySwapchainResources()
    {
        _crt.ReleaseSwapchain();
        foreach (var semaphore in _renderFinished)
            Device.DestroySemaphore(semaphore, null);
        _renderFinished = [];
        _images = [];
    }

    public void Dispose()
    {
        Device.WaitIdle();
        DestroySwapchainResources();
        Device.DestroySwapchainKHR(_swapchain, null);
        _crt.Dispose();
        DestroyReadback();
        DestroyCanvasResources();
        if (!_timestamps.IsNull())
            Device.DestroyQueryPool(_timestamps, null);
        if (!_acquireFence.IsNull())
            Device.DestroyFence(_acquireFence, null);
        for (var i = 0; i < FramesInFlight; i++)
        {
            Device.DestroySemaphore(_imageAvailable[i], null);
            Device.DestroyFence(_inFlight[i], null);
        }
        Device.DestroyCommandPool(_commandPool, null);
        if (!_ownsDevice)
        {
            if (!_surface.IsNull())
                _window.DestroySurface(_instance, _surface);
            _surface = default;
            return;
        }
        Device.Dispose();
        if (!_surface.IsNull())
            _window.DestroySurface(_instance, _surface);
        if (!_messenger.IsNull())
            _instance.DestroyDebugUtilsMessengerEXT(_messenger, null);
        _instance.Dispose();
    }
}
