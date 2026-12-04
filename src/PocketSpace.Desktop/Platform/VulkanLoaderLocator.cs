namespace PocketSpace.Desktop.Platform;

/// <summary>
/// macOS: SDL dlopen()s the Vulkan loader by bare name, but the dotnet host runs with the hardened
/// runtime, so /usr/local/lib (where the LunarG Vulkan SDK installs libvulkan + MoltenVK) is not
/// searched. Point SDL's SDL_VULKAN_LIBRARY hint at an absolute path instead.
/// </summary>
public static class VulkanLoaderLocator
{
    public static void ConfigureSdlHint()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SDL_VULKAN_LIBRARY")))
            return; // explicit override wins

        var candidates = new List<string>();
        var sdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!string.IsNullOrEmpty(sdk))
            candidates.Add(Path.Combine(sdk, "lib", "libvulkan.1.dylib"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "libvulkan.1.dylib"));
        candidates.Add("/usr/local/lib/libvulkan.1.dylib");
        candidates.Add("/opt/homebrew/lib/libvulkan.1.dylib");

        foreach (var path in candidates)
            if (File.Exists(path))
            {
                Sdl.PInvoke.SetHint(Sdl.Constants.HintVulkanLibrary, path);
                return;
            }
        Console.WriteLine(
            "[Vulkan] No Vulkan loader found. Install the Vulkan SDK (includes MoltenVK) or set SDL_VULKAN_LIBRARY."
        );
    }
}
