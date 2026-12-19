using System.Reflection;
using System.Runtime.InteropServices;
using PocketSpace.Game;
using Brutal;
using Brutal.Pointers.Extensions;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;

namespace PocketSpace.Platform.Rendering;

/// <summary>
/// CRT post-process: canvas -> bright-pass at half res -> separable gaussian blur (ping-pong) ->
/// composite into the swapchain with curvature, scanlines, aperture grille, chromatic aberration,
/// vignette, rounded corners and additive bloom. Shaders are prebuilt SPIR-V embedded in the assembly.
/// Active shockwaves go to the bright-pass and composite in a small uniform buffer (binding 2, one dynamic-offset
/// slice per frame in flight); 16 waves don't fit the 128-byte push-constant minimum.
/// </summary>
public sealed unsafe class CrtRenderer : IDisposable
{
    private const VkFormat BloomFormat = VkFormat.R16G16B16A16SFloat;
    private const int PushSize = 16 * sizeof(float);
    private const int WaveFloats = 4 + ShockwaveBuffer.Capacity * 12; // header vec4 + 3 vec4 per wave (std140)
    private const int WaveBytes = WaveFloats * sizeof(float);
    private const int WaveSlice = 1024; // >= WaveBytes and a multiple of any minUniformBufferOffsetAlignment (<= 256)

    private readonly DeviceEx _device;
    private readonly Func<VkMemoryPropertyFlags, int, int> _memoryType;
    private readonly int _canvasWidth;
    private readonly int _canvasHeight;
    /// <summary>Bloom targets are the canvas size divided by this (2 or 4); the bright-pass downsamples by it.</summary>
    private const int BloomDivisor = 2;

    /// <summary>Largest per-pass blur radius (texels): the outer bilinear taps then sit ~4 texels out, still smooth.</summary>
    private const float MaxPassRadius = 1.25f;
    private readonly int _bloomWidth;
    private readonly int _bloomHeight;

    private readonly VkSampler _sampler;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _setBright, _setFromA, _setFromB, _setComposite;
    private readonly VkRenderPass _offscreenPass;
    private readonly VkShaderModule _vert, _brightFrag, _blurFrag, _crtFrag;
    private readonly VkPipeline _bright, _brightNoWaves, _blur;
    private readonly Target _bloomA, _bloomB;
    private readonly VkBuffer _waveBuffer;
    private readonly VkDeviceMemory _waveMemory;
    private readonly float* _waveMapped;

    private VkRenderPass _presentPass;
    private VkPipeline _composite, _compositeNoWaves;
    private VkFormat _swapFormat = VkFormat.Undefined;
    private VkImageView[] _swapViews = [];
    private VkFramebuffer[] _swapFramebuffers = [];

    private readonly record struct Target(VkImage Image, VkDeviceMemory Memory, VkImageView View, VkFramebuffer Framebuffer);

    public CrtRenderer(
        DeviceEx device,
        Func<VkMemoryPropertyFlags, int, int> memoryType,
        VkImageView canvasView,
        int canvasWidth,
        int canvasHeight,
        int framesInFlight
    )
    {
        _device = device;
        _memoryType = memoryType;
        _canvasWidth = canvasWidth;
        _canvasHeight = canvasHeight;
        _bloomWidth = Math.Max(1, canvasWidth / BloomDivisor);
        _bloomHeight = Math.Max(1, canvasHeight / BloomDivisor);

        _sampler = device.CreateSampler(
            new VkSamplerCreateInfo
            {
                MagFilter = VkFilter.Linear,
                MinFilter = VkFilter.Linear,
                MipmapMode = VkSamplerMipmapMode.Nearest,
                AddressModeU = VkSamplerAddressMode.ClampToEdge,
                AddressModeV = VkSamplerAddressMode.ClampToEdge,
                AddressModeW = VkSamplerAddressMode.ClampToEdge,
                BorderColor = VkBorderColor.FloatOpaqueBlack,
                MaxAnisotropy = 1f,
            },
            null
        );

        // One layout for every pass: binding 0 = source image, binding 1 = bloom (composite only),
        // binding 2 = shockwaves (bright-pass and composite; dynamic offset picks the frame's slice)
        var bindings = stackalloc VkDescriptorSetLayoutBinding[3];
        for (var i = 0; i < 3; i++)
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i,
                DescriptorType = i < 2 ? VkDescriptorType.CombinedImageSampler : VkDescriptorType.UniformBufferDynamic,
                DescriptorCount = 1,
                StageFlags = VkShaderStageFlags.FragmentBit,
            };
        _setLayout = device.CreateDescriptorSetLayout(
            new VkDescriptorSetLayoutCreateInfo { BindingCount = 3, Bindings = bindings },
            null
        );
        var pushRange = new VkPushConstantRange
        {
            StageFlags = VkShaderStageFlags.FragmentBit,
            Offset = ByteSize32.Zero,
            Size = (ByteSize32)PushSize,
        };
        _layout = device.CreatePipelineLayout([_setLayout], [pushRange], null);

        var poolSizes = stackalloc VkDescriptorPoolSize[2];
        poolSizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 8 };
        poolSizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.UniformBufferDynamic, DescriptorCount = 4 };
        _pool = device.CreateDescriptorPool(
            new VkDescriptorPoolCreateInfo { MaxSets = 4, PoolSizeCount = 2, PoolSizes = poolSizes },
            null
        );

        // Shockwave uniforms: persistently mapped, host-coherent, one slice per frame in flight
        _waveBuffer = device.CreateBuffer(
            new VkBufferCreateInfo
            {
                Size = (ByteSize64)(ulong)(WaveSlice * framesInFlight),
                Usage = VkBufferUsageFlags.UniformBufferBit,
                SharingMode = VkSharingMode.Exclusive,
            },
            null
        );
        var waveRequirements = device.GetBufferMemoryRequirements(_waveBuffer);
        _waveMemory = device.AllocateMemory(
            new VkMemoryAllocateInfo
            {
                AllocationSize = waveRequirements.Size,
                MemoryTypeIndex = memoryType(
                    VkMemoryPropertyFlags.HostVisibleBit | VkMemoryPropertyFlags.HostCoherentBit,
                    waveRequirements.MemoryTypeBits
                ),
            },
            null
        );
        device.BindBufferMemory(_waveBuffer, _waveMemory, ByteSize.Zero);
        _waveMapped = (float*)(void*)device.MapMemory(new MapInfo(_waveMemory));
        new Span<byte>(_waveMapped, WaveSlice * framesInFlight).Clear();

        _offscreenPass = CreateRenderPass(BloomFormat, offscreen: true);
        _bloomA = CreateTarget();
        _bloomB = CreateTarget();

        _setBright = AllocateSet(canvasView, canvasView);
        _setFromA = AllocateSet(_bloomA.View, _bloomA.View);
        _setFromB = AllocateSet(_bloomB.View, _bloomB.View);
        _setComposite = AllocateSet(canvasView, _bloomA.View);

        _vert = LoadShader("fullscreen.vert.spv");
        _brightFrag = LoadShader("bright.frag.spv");
        _blurFrag = LoadShader("blur.frag.spv");
        _crtFrag = LoadShader("crt.frag.spv");
        _bright = CreatePipeline(_brightFrag, _offscreenPass, waves: true);
        _brightNoWaves = CreatePipeline(_brightFrag, _offscreenPass, waves: false);
        _blur = CreatePipeline(_blurFrag, _offscreenPass);
    }

    /// <summary>Call after every swapchain (re)build.</summary>
    public void SetSwapchain(VkFormat format, VkImage[] images, VkExtent2D extent)
    {
        ReleaseSwapchain();
        if (format != _swapFormat)
        {
            if (!_composite.IsNull())
            {
                _device.DestroyPipeline(_composite, null);
                _device.DestroyPipeline(_compositeNoWaves, null);
            }
            if (!_presentPass.IsNull())
                _device.DestroyRenderPass(_presentPass, null);
            _presentPass = CreateRenderPass(format, offscreen: false);
            _composite = CreatePipeline(_crtFrag, _presentPass, waves: true);
            _compositeNoWaves = CreatePipeline(_crtFrag, _presentPass, waves: false);
            _swapFormat = format;
        }
        _swapViews = new VkImageView[images.Length];
        _swapFramebuffers = new VkFramebuffer[images.Length];
        for (var i = 0; i < images.Length; i++)
        {
            _swapViews[i] = CreateView(images[i], format);
            _swapFramebuffers[i] = CreateFramebuffer(_presentPass, _swapViews[i], extent.Width, extent.Height);
        }
    }

    public void ReleaseSwapchain()
    {
        foreach (var fb in _swapFramebuffers)
            _device.DestroyFramebuffer(fb, null);
        foreach (var view in _swapViews)
            _device.DestroyImageView(view, null);
        _swapFramebuffers = [];
        _swapViews = [];
    }

    /// <summary>Records all passes. The canvas must already be in SHADER_READ_ONLY_OPTIMAL.</summary>
    public void Record(
        CommandBuffer cb,
        int slot,
        int imageIndex,
        VkExtent2D extent,
        Letterbox box,
        CrtSettings s,
        ShockwaveBuffer? waves,
        System.Numerics.Vector2 shake = default,
        VkQueryPool timestamps = default,
        int bloomDoneQuery = 0
    )
    {
        Span<float> p = stackalloc float[16];
        _waveOffset = slot * WaveSlice;
        var waveCount = WriteWaves(new Span<float>(_waveMapped + slot * WaveSlice / sizeof(float), WaveFloats), s.Shockwave, waves);

        // Bright-pass + downsample into A
        BeginPass(cb, _offscreenPass, _bloomA.Framebuffer, _bloomWidth, _bloomHeight, clear: false);
        Viewport(cb, 0, 0, _bloomWidth, _bloomHeight);
        p.Clear();
        p[0] = s.BloomThreshold;
        p[1] = MathF.Max(s.BloomKnee, 0.001f);
        p[2] = BloomDivisor;
        Draw(cb, waveCount > 0 ? _bright : _brightNoWaves, _setBright, p);
        cb.EndRenderPass();

        // Gaussian blur, ping-pong A -> B -> A. bloomPasses describes the look: pass i blurs with radius r * (1 + i),
        // so the result is one gaussian with the summed variance. Each pass costs a full render pass (mostly fixed
        // overhead on mobile tilers), so as few passes as keep the tap spacing smooth produce that same variance.
        var passes = Math.Clamp(s.BloomPasses, 0, 4);
        var variance = 0f;
        for (var i = 0; i < passes; i++)
            variance += MathF.Pow(s.BloomRadius * (1f + i), 2f);
        var total = MathF.Sqrt(variance) * 2f / BloomDivisor; // in half-canvas-resolution texels
        var actual = passes == 0 ? 0 : Math.Clamp((int)MathF.Ceiling(total / MaxPassRadius), 1, passes);
        var radius = actual == 0 ? 0f : total / MathF.Sqrt(actual);
        for (var i = 0; i < actual; i++)
        {
            BeginPass(cb, _offscreenPass, _bloomB.Framebuffer, _bloomWidth, _bloomHeight, clear: false);
            Viewport(cb, 0, 0, _bloomWidth, _bloomHeight);
            p.Clear();
            p[0] = radius / _bloomWidth;
            Draw(cb, _blur, _setFromA, p);
            cb.EndRenderPass();

            BeginPass(cb, _offscreenPass, _bloomA.Framebuffer, _bloomWidth, _bloomHeight, clear: false);
            Viewport(cb, 0, 0, _bloomWidth, _bloomHeight);
            p.Clear();
            p[1] = radius / _bloomHeight;
            Draw(cb, _blur, _setFromB, p);
            cb.EndRenderPass();
        }

        if (!timestamps.IsNull())
            cb.WriteTimestamp(VkPipelineStageFlags.ColorAttachmentOutputBit, timestamps, bloomDoneQuery);

        // Composite into the letterboxed area of the swapchain image (bars cleared to black)
        BeginPass(cb, _presentPass, _swapFramebuffers[imageIndex], extent.Width, extent.Height, clear: true);
        Viewport(cb, box.X, box.Y, box.Width, box.Height);
        p[0] = box.Width;
        p[1] = box.Height;
        p[2] = _canvasWidth;
        p[3] = _canvasHeight;
        p[4] = s.BloomStrength;
        p[5] = s.ScanlineIntensity;
        p[6] = s.MaskIntensity;
        p[7] = s.Curvature;
        p[8] = s.Vignette;
        p[9] = s.CornerRadius;
        p[10] = s.ChromaticAberration;
        p[11] = s.Brightness;
        // The look is tuned at about CrtPixelsPerCanvasPixel output pixels per canvas pixel. Denser screens (Retina
        // Macs at x7..x10) group output pixels into larger dots, so the pixel edges stay soft and the aperture grille
        // stays visible, instead of razor-edged blocks with a mask too fine to see.
        var pixelsPerCanvas = MathF.Max(1f, box.Width / (float)_canvasWidth);
        var dot = MathF.Max(1f, MathF.Round(pixelsPerCanvas / Resolution.CrtPixelsPerCanvasPixel));
        p[12] = pixelsPerCanvas / dot;
        p[13] = s.MaskScale * dot;
        p[14] = shake.X / _canvasWidth; // screen shake in canvas UV: the image moves inside the fixed tube
        p[15] = shake.Y / _canvasHeight;
        Draw(cb, waveCount > 0 ? _composite : _compositeNoWaves, _setComposite, p);
        cb.EndRenderPass();
    }

    /// <summary>
    /// Packs the active waves (the slot's previous frame has finished, so its slice is free) as shockwave.glsl reads
    /// them: centres in canvas UV; radius, half-widths and displacement in canvas-height units; lift and rim already
    /// faded by the wave's age. Disabled or none active -> count 0 (no warp, lift or rim).
    /// </summary>
    private int WriteWaves(Span<float> u, ShockwaveSettings settings, ShockwaveBuffer? waves)
    {
        u[0] = 0f; // only the header and the active waves are read, so the rest needs no clearing
        u[1] = _canvasWidth / (float)_canvasHeight;
        u[2] = Math.Clamp(settings.Chromatic, 0f, 1f);
        u[3] = settings.WarpScanlines ? MathF.Max(0f, settings.ScanlineBend) : 0f;
        if (waves == null || !settings.Enabled)
            return 0;
        var h = (float)_canvasHeight;
        var glow = Math.Clamp(waves.Glow, 0f, 1f);
        var n = 0;
        foreach (ref readonly var w in waves.Slots)
        {
            if (!w.Active)
                continue;
            var state = ShockwaveBuffer.Evaluate(w, settings);
            if (state.Fade < 0.002f)
                continue; // fully faded: invisible
            var o = 4 + n * 12;
            u[o] = w.Position.X / _canvasWidth;
            u[o + 1] = w.Position.Y / h;
            u[o + 2] = state.Radius / h;
            u[o + 3] = state.Thickness / h;
            u[o + 4] = state.Amplitude / h;
            u[o + 5] = MathF.Max(0f, settings.RingBlackLift) * state.Fade * glow;
            u[o + 6] = MathF.Max(0f, settings.RimIntensity) * state.Fade * glow;
            u[o + 7] = Math.Clamp(settings.RimWidth, 0.25f, state.Thickness) / h;
            u[o + 8] = (w.Color & 0xFF) / 255f; // canvas colours are 0xAABBGGRR
            u[o + 9] = ((w.Color >> 8) & 0xFF) / 255f;
            u[o + 10] = ((w.Color >> 16) & 0xFF) / 255f;
            u[o + 11] = 0f;
            n++;
        }
        u[0] = n;
        return n;
    }

    private int _waveOffset;

    private void Draw(CommandBuffer cb, VkPipeline pipeline, VkDescriptorSet set, ReadOnlySpan<float> push)
    {
        cb.BindPipeline(VkPipelineBindPoint.Graphics, pipeline);
        cb.BindDescriptorSets(VkPipelineBindPoint.Graphics, _layout, 0, [set], [(ByteSize32)_waveOffset]);
        cb.PushConstants(_layout, VkShaderStageFlags.FragmentBit, 0, MemoryMarshal.AsBytes(push));
        cb.Draw(3, 1, 0, 0);
    }

    private static void Viewport(CommandBuffer cb, int x, int y, int width, int height)
    {
        cb.SetViewport(
            0,
            [new VkViewport { X = x, Y = y, Width = width, Height = height, MinDepth = 0f, MaxDepth = 1f }]
        );
        cb.SetScissor(0, [new VkRect2D { Offset = new VkOffset2D(x, y), Extent = new VkExtent2D(width, height) }]);
    }

    private static void BeginPass(CommandBuffer cb, VkRenderPass pass, VkFramebuffer fb, int width, int height, bool clear)
    {
        var clearValue = new VkClearValue { Color = new VkClearColorValue { Float32 = new Brutal.Numerics.float4(0f, 0f, 0f, 1f) } };
        cb.BeginRenderPass(
            new VkRenderPassBeginInfo
            {
                RenderPass = pass,
                Framebuffer = fb,
                RenderArea = new VkRect2D(new VkExtent2D(width, height)),
                ClearValueCount = clear ? 1 : 0,
                ClearValues = clear ? &clearValue : null,
            },
            VkSubpassContents.Inline
        );
    }

    private VkRenderPass CreateRenderPass(VkFormat format, bool offscreen)
    {
        var attachment = new VkAttachmentDescription
        {
            Format = format,
            Samples = VkSampleCountFlags._1Bit,
            // Offscreen passes overwrite every pixel; the swapchain pass clears its letterbox bars
            LoadOp = offscreen ? VkAttachmentLoadOp.DontCare : VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
            StencilLoadOp = VkAttachmentLoadOp.DontCare,
            StencilStoreOp = VkAttachmentStoreOp.DontCare,
            InitialLayout = VkImageLayout.Undefined,
            FinalLayout = offscreen ? VkImageLayout.ShaderReadOnlyOptimal : VkImageLayout.PresentSrcKHR,
        };
        var colorRef = new VkAttachmentReference { Attachment = 0, Layout = VkImageLayout.ColorAttachmentOptimal };
        var subpass = new VkSubpassDescription
        {
            PipelineBindPoint = VkPipelineBindPoint.Graphics,
            ColorAttachmentCount = 1,
            ColorAttachments = &colorRef,
        };
        var dependencies = stackalloc VkSubpassDependency[2];
        // Before: wait for earlier reads of this image (and, for the swapchain, the acquire)
        dependencies[0] = new VkSubpassDependency
        {
            SrcSubpass = VK.SUBPASS_EXTERNAL,
            DstSubpass = 0,
            SrcStageMask = VkPipelineStageFlags.FragmentShaderBit | VkPipelineStageFlags.ColorAttachmentOutputBit,
            DstStageMask = VkPipelineStageFlags.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags.None,
            DstAccessMask = VkAccessFlags.ColorAttachmentWriteBit,
        };
        // After: later passes sample the result
        dependencies[1] = new VkSubpassDependency
        {
            SrcSubpass = 0,
            DstSubpass = VK.SUBPASS_EXTERNAL,
            SrcStageMask = VkPipelineStageFlags.ColorAttachmentOutputBit,
            DstStageMask = VkPipelineStageFlags.FragmentShaderBit,
            SrcAccessMask = VkAccessFlags.ColorAttachmentWriteBit,
            DstAccessMask = VkAccessFlags.ShaderReadBit,
        };
        return _device.CreateRenderPass(
            new VkRenderPassCreateInfo
            {
                AttachmentCount = 1,
                Attachments = &attachment,
                SubpassCount = 1,
                Subpasses = &subpass,
                DependencyCount = offscreen ? 2 : 1,
                Dependencies = dependencies,
            },
            null
        );
    }

    private Target CreateTarget()
    {
        var image = _device.CreateImage(
            new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = BloomFormat,
                Extent = new VkExtent3D(_bloomWidth, _bloomHeight, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.ColorAttachmentBit | VkImageUsageFlags.SampledBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            },
            null
        );
        var requirements = _device.GetImageMemoryRequirements(image);
        var memory = _device.AllocateMemory(
            new VkMemoryAllocateInfo
            {
                AllocationSize = requirements.Size,
                MemoryTypeIndex = _memoryType(VkMemoryPropertyFlags.DeviceLocalBit, requirements.MemoryTypeBits),
            },
            null
        );
        _device.BindImageMemory(image, memory, ByteSize.Zero);
        var view = CreateView(image, BloomFormat);
        return new Target(image, memory, view, CreateFramebuffer(_offscreenPass, view, _bloomWidth, _bloomHeight));
    }

    private VkImageView CreateView(VkImage image, VkFormat format) =>
        _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    LevelCount = 1,
                    LayerCount = 1,
                },
            },
            null
        );

    private VkFramebuffer CreateFramebuffer(VkRenderPass pass, VkImageView view, int width, int height) =>
        _device.CreateFramebuffer(
            new VkFramebufferCreateInfo
            {
                RenderPass = pass,
                AttachmentCount = 1,
                Attachments = &view,
                Width = width,
                Height = height,
                Layers = 1,
            },
            null
        );

    private VkDescriptorSet AllocateSet(VkImageView source, VkImageView bloom)
    {
        var layout = _setLayout;
        Span<VkDescriptorSet> sets = stackalloc VkDescriptorSet[1];
        _device.AllocateDescriptorSets(
            new VkDescriptorSetAllocateInfo { DescriptorPool = _pool, DescriptorSetCount = 1, SetLayouts = &layout },
            sets
        );
        var waveInfo = new VkDescriptorBufferInfo { Buffer = _waveBuffer, Offset = ByteSize64.Zero, Range = (ByteSize64)(ulong)WaveBytes };
        var images = stackalloc VkDescriptorImageInfo[2];
        images[0] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = source, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        images[1] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = bloom, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        _device.UpdateDescriptorSets(
            [
                new VkWriteDescriptorSet
                {
                    DstSet = sets[0],
                    DstBinding = 0,
                    DescriptorCount = 1,
                    DescriptorType = VkDescriptorType.CombinedImageSampler,
                    ImageInfo = &images[0],
                },
                new VkWriteDescriptorSet
                {
                    DstSet = sets[0],
                    DstBinding = 1,
                    DescriptorCount = 1,
                    DescriptorType = VkDescriptorType.CombinedImageSampler,
                    ImageInfo = &images[1],
                },
                new VkWriteDescriptorSet
                {
                    DstSet = sets[0],
                    DstBinding = 2,
                    DescriptorCount = 1,
                    DescriptorType = VkDescriptorType.UniformBufferDynamic,
                    BufferInfo = &waveInfo,
                },
            ],
            []
        );
        return sets[0];
    }

    private VkShaderModule LoadShader(string name)
    {
        using var stream =
            Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Shader {name} isn't embedded (see Shaders/Shaders.targets).");
        var code = new byte[stream.Length];
        stream.ReadExactly(code);
        fixed (byte* codePtr = code)
            return _device.CreateShaderModule(
                new VkShaderModuleCreateInfo { CodeSize = (ByteSize)code.Length, Code = (int*)codePtr },
                null
            );
    }

    private VkPipeline CreatePipeline(VkShaderModule fragment, VkRenderPass pass, bool waves = true)
    {
        var entry = "main"u8;
        var wavesFlag = waves ? 1 : 0; // constant_id 0 (kWaves in shockwave.glsl), a 32-bit bool
        var mapEntry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (ByteSize32)0, Size = (ByteSize)sizeof(int) };
        var specialization = new VkSpecializationInfo
        {
            MapEntryCount = 1,
            MapEntries = &mapEntry,
            DataSize = (ByteSize)sizeof(int),
            Data = &wavesFlag,
        };
        Span<VkPipelineShaderStageCreateInfo> stages =
        [
            new() { Stage = VkShaderStageFlags.VertexBit, Module = _vert, Name = entry.AsPointer() },
            new()
            {
                Stage = VkShaderStageFlags.FragmentBit,
                Module = fragment,
                Name = entry.AsPointer(),
                SpecializationInfo = &specialization,
            },
        ];
        var vertexInput = new VkPipelineVertexInputStateCreateInfo();
        var inputAssembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
        var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
        var raster = new VkPipelineRasterizationStateCreateInfo
        {
            PolygonMode = VkPolygonMode.Fill,
            CullMode = VkCullModeFlags.None,
            FrontFace = VkFrontFace.CounterClockwise,
            LineWidth = 1f,
        };
        var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
        var blendAttachment = new VkPipelineColorBlendAttachmentState
        {
            ColorWriteMask =
                VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
        };
        var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
        Span<VkDynamicState> dynamicStates = [VkDynamicState.Viewport, VkDynamicState.Scissor];
        var dynamicState = new VkPipelineDynamicStateCreateInfo
        {
            DynamicStateCount = dynamicStates.Length,
            DynamicStates = dynamicStates.AsPointer(),
        };

        VkPipeline pipeline;
        _device.CreateGraphicsPipelines(
            default,
            [
                new VkGraphicsPipelineCreateInfo
                {
                    StageCount = stages.Length,
                    Stages = stages.AsPointer(),
                    VertexInputState = &vertexInput,
                    InputAssemblyState = &inputAssembly,
                    ViewportState = &viewport,
                    RasterizationState = &raster,
                    MultisampleState = &multisample,
                    ColorBlendState = &blend,
                    DynamicState = &dynamicState,
                    Layout = _layout,
                    RenderPass = pass,
                    Subpass = 0,
                },
            ],
            default,
            new Span<VkPipeline>(&pipeline, 1)
        );
        return pipeline;
    }

    public void Dispose()
    {
        ReleaseSwapchain();
        foreach (var t in new[] { _bloomA, _bloomB })
        {
            _device.DestroyFramebuffer(t.Framebuffer, null);
            _device.DestroyImageView(t.View, null);
            _device.DestroyImage(t.Image, null);
            _device.FreeMemory(t.Memory, null);
        }
        foreach (var p in new[] { _bright, _brightNoWaves, _blur, _composite, _compositeNoWaves })
            if (!p.IsNull())
                _device.DestroyPipeline(p, null);
        foreach (var m in new[] { _vert, _brightFrag, _blurFrag, _crtFrag })
            _device.DestroyShaderModule(m, null);
        _device.DestroyRenderPass(_offscreenPass, null);
        if (!_presentPass.IsNull())
            _device.DestroyRenderPass(_presentPass, null);
        _device.DestroyDescriptorPool(_pool, null);
        _device.UnmapMemory(_waveMemory);
        _device.DestroyBuffer(_waveBuffer, null);
        _device.FreeMemory(_waveMemory, null);
        _device.DestroyPipelineLayout(_layout, null);
        _device.DestroyDescriptorSetLayout(_setLayout, null);
        _device.DestroySampler(_sampler, null);
    }
}
