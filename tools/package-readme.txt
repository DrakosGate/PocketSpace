POCKET SPACE  -  version @VERSION@
================================

Mine Ore in The Asteroid Belt. Bring it back to The Hold to upgrade your Ship.
Everything you need is in the folder for your platform; no .NET install is required.

Fly with the arrows or WASD. Hold B to turn without thrust. Space fires. Esc pauses.
Press R at the hangar for the Workshop. Hold R at a wormhole to launch.
In The Belt, hold R for 5 seconds to return to The Hold with your Cargo.
Gamepad prompts default to Nintendo. B fires and confirms, X interacts, A goes back and + pauses.
In The Hold, pause and open Settings > Controller Type to choose Nintendo, PSX or Xbox labels.
F2 toggles the CRT effect.
Progress is saved per user (Windows: %APPDATA%\PocketSpace, macOS: ~/Library/Application Support/PocketSpace,
Linux: ~/.local/share/PocketSpace, Android: the app's private storage).


WINDOWS (Windows/PocketSpace)
-----------------------------
Requirements: Windows 10/11 64-bit (x64), a GPU with an up-to-date Vulkan driver (NVIDIA, AMD and Intel
drivers include it; vulkan-1.dll comes with the driver).
Run: open the PocketSpace folder and double-click PocketSpace.exe. Keep the whole folder together
(SDL3.dll, the .dll files and data\ must stay next to the exe).
SmartScreen may warn that the app is unrecognised (it is not code-signed): "More info" -> "Run anyway".


MACOS (macOS/PocketSpace.app)
-----------------------------
Requirements: an Apple Silicon Mac (M1 or later), macOS 12 or newer. Nothing else: the Vulkan loader and
MoltenVK (Vulkan on Metal) are bundled inside the app.
Run: copy PocketSpace.app to Applications (or anywhere) and open it.
The app is ad-hoc signed, not notarised, so Gatekeeper blocks the first launch of a downloaded copy:
  - right-click (or Control-click) PocketSpace.app -> Open -> Open, or
  - System Settings -> Privacy & Security -> "Open Anyway", or
  - in Terminal:  xattr -dr com.apple.quarantine /path/to/PocketSpace.app
Licences for the bundled Vulkan loader and MoltenVK (Apache 2.0) and SDL are in macOS/licenses and in
PocketSpace.app/Contents/Resources/licenses.


LINUX (Linux/PocketSpace, or Linux/PocketSpace-@VERSION@-linux-x64.tar.gz)
------------------------------------------------------------------------
Requirements: 64-bit x86 Linux (glibc), X11 or Wayland, the Vulkan loader (libvulkan.so.1: package
"libvulkan1" on Debian/Ubuntu, "vulkan-loader" on Fedora/Arch) and a Vulkan GPU driver (Mesa or NVIDIA).
Run:  tar xzf PocketSpace-@VERSION@-linux-x64.tar.gz && ./PocketSpace/pocketspace.sh


ANDROID (Android/PocketSpace-@VERSION@-arm64.apk)
------------------------------------------------
Requirements: a 64-bit ARM (arm64) device with Android 7.0+ and Vulkan support.
Install: copy the APK to the device and open it (allow "install unknown apps"), or  adb install -r <apk>.
The APK is signed with the Pocket Space release key. Builds signed with a different key (e.g. older
debug builds) can't be updated in place: uninstall the old one first (this deletes its save).
The .aab (if present) is for Google Play upload.


Licences: third-party notices (SDL and others) are in each platform's licenses folder.
