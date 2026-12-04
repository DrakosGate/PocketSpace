using System.Runtime.InteropServices;

namespace PocketSpace.Platform;

/// <summary>
/// macOS: SDL dlopen()s the Vulkan loader by bare name, but the dotnet host runs with the hardened
/// runtime, so /usr/local/lib (where the LunarG Vulkan SDK installs libvulkan + MoltenVK) is not
/// searched. Point SDL's SDL_VULKAN_LIBRARY hint at an absolute path instead.
/// A packaged PocketSpace.app carries its own loader + MoltenVK (Contents/Frameworks, ICD manifest in
/// Contents/Resources/vulkan/icd.d); those win over an installed Vulkan SDK.
/// </summary>
public static partial class VulkanLoaderLocator
{
    public static void ConfigureSdlHint()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SDL_VULKAN_LIBRARY")))
            return; // explicit override wins

        // Contents/MacOS -> Contents/Frameworks + Contents/Resources inside the app bundle
        var contents = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        var bundledLoader = Path.Combine(contents, "Frameworks", "libvulkan.1.dylib");
        var bundledIcd = Path.Combine(contents, "Resources", "vulkan", "icd.d", "MoltenVK_icd.json");
        if (File.Exists(bundledLoader))
        {
            // The loader would otherwise also pick up system drivers (/usr/local/share/vulkan/icd.d); use ours only.
            // The native environment must be set: Environment.SetEnvironmentVariable doesn't reach getenv() on Unix.
            if (File.Exists(bundledIcd)
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VK_DRIVER_FILES"))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VK_ICD_FILENAMES")))
            {
                SetEnv("VK_DRIVER_FILES", bundledIcd, 1);
                HostLog.Write($"[Vulkan] driver: {bundledIcd}");
            }
            Use(bundledLoader);
            return;
        }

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
                Use(path);
                return;
            }
        HostLog.Write(
            "[Vulkan] No Vulkan loader found. Install the Vulkan SDK (includes MoltenVK) or set SDL_VULKAN_LIBRARY."
        );
    }

    private static void Use(string path)
    {
        Sdl.PInvoke.SetHint(Sdl.Constants.HintVulkanLibrary, path);
        HostLog.Write($"[Vulkan] loader: {path}");
    }

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetEnv(string name, string value, int overwrite);
}
