using Brutal.VulkanApi;

namespace PocketSpace.Platform.Rendering;

/// <summary>
/// Where the presenter gets its window: an SDL window on desktop, an ANativeWindow on Android later.
/// </summary>
public interface IVulkanSurfaceSource
{
    IEnumerable<string> InstanceExtensions { get; }
    VkExtent2D PixelSize { get; }
    VkSurfaceKHR CreateSurface(Instance instance);
    void DestroySurface(Instance instance, VkSurfaceKHR surface);
}

public sealed class SdlSurfaceSource(SdlWindow window) : IVulkanSurfaceSource
{
    public IEnumerable<string> InstanceExtensions => Sdl.Vulkan.GetInstanceExtensions();

    public VkExtent2D PixelSize
    {
        get
        {
            Sdl.Video.GetWindowSizeInPixels(window, out var width, out var height);
            return new VkExtent2D(width, height);
        }
    }

    public VkSurfaceKHR CreateSurface(Instance instance) =>
        new((ulong)Sdl.Vulkan.CreateSurface(window, instance.VkHandle));

    public void DestroySurface(Instance instance, VkSurfaceKHR surface) =>
        Sdl.Vulkan.DestroySurface(instance.VkHandle, (nint)surface.VkHandle);
}
