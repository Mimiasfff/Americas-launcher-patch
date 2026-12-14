Mimi's Americas Launcher Patcher 1.2.0 for Linux x86-64

Get the original AmericasLauncher-v0.1.7-linux-x64.tar.gz from
https://github.com/isaac-btw/AmericasLauncher-linux/releases/tag/v0.1.7
Extract it to a writable folder. Only the AmericasLauncher binary from
that archive is supported. AppImages and other versions won't pass verification.

Run ./mimi-patcher from this extracted folder as your normal user. On Arch
you can instead install the matching .pkg.tar.zst with sudo pacman -U and
open Mimi's Americas Launcher Patcher from the app menu. To build that
package, put the generated PKGBUILD and the patcher tar.gz in a clean
directory and run makepkg -s as a normal user.

The .NET runtime is included. Use X11 or XWayland, GTK 3 or a desktop portal
for file dialogs, and xdg-utils for opening folders. The launcher needs ICU.
Install your own game and a compatible runner following upstream's instructions.

1. Browse to the original AmericasLauncher and choose Create patched copy.
   By default it creates ~/.local/share/mimi-patcher/Play. Change selects
   a different parent folder. Launch patched copy opens that launcher.
2. Optional in-place install. Close the game and launcher. Replace original
   keeps AmericasLauncher.mimi.bak beside your original. Leave it there.
   Select the same installed launcher and use Restore original to undo it.
3. In the launcher, configure your game and runners first. On the Play GTA VI
   tab choose Refresh, a runner and supported console and window options.
   Default uses that runner's settings. Discord messages and images are public
   when displayed. Leave them blank to use the default presence.
4. Close the game and launcher before transferring saves. Export a backup
   first. Runner saves are normally under the launcher data folder in
   prefix/drive_c/users/steamuser/AppData/Local. Use Folder to select a
   custom saves directory. Import can replace matching story slots.
5. The Log tab shows this session. Check it for personal paths before sharing.
   Press F1 to export source. Ctrl+Tab changes tabs.

Updates
Check for updates contacts the Mimiasfff/Americas-launcher-patch GitHub
releases page at startup and every six hours. Click the button to check
manually. It flashes orange for a new stable release and shows its version.
Confirm to download it. The patcher checks the file size and GitHub SHA-256.
A portable install restarts with the new binary and keeps a .previous backup.
For Arch packages, copy the command from the prompt, close the patcher and
run the command in a terminal. The downloaded package is in a temporary
folder. Pacman manages the installed files. Your Play folder stays separate.

Data defaults to ~/.local/share/AmericasLauncher. Keep your Play folder
and launcher backup when updating the patcher. Removing the Arch package
leaves per-user data in place.

Building from source on Arch
Install base-devel, dotnet-sdk 10, git, patch, curl, tar and libarchive.
From the source root run bash Mimi/Linux/Build.sh. The script verifies
the stock release, applies the patch to a pinned upstream commit, runs
offline tests and compares the generated Play copy with the patched build.
It needs NuGet packages and the upstream repository and release archive.
Use --upstream PATH for a local git checkout containing v0.1.7,
--original FILE for the stock tar.gz and --out DIR for the release folder.
