using AmericasLauncher.Services;
#if LINUX
using Avalonia.Automation;
using Avalonia.Input.Platform;
#endif

namespace Mimi;

sealed partial class Patcher
{
    readonly CancellationTokenSource updateStop = new();
    readonly TabButton updateButton = new();
    PatcherRelease? available;
    bool checkingUpdate, installingUpdate;
    int blinkCount;

    void AddUpdater()
    {
#if LINUX
        Retro.Place(stage, updateButton, 301, 95, 150, 26);
        Retro.Tip(updateButton, "Check GitHub for patcher updates");
        Opened += (_, _) => _ = WatchUpdates();
        Closed += (_, _) => updateStop.Cancel();
#else
        updateButton.Bounds = new Rectangle(301, 95, 150, 26);
        updateButton.Font = Face(13, true);
        Controls.Add(updateButton);
        tip.SetToolTip(updateButton, "Check GitHub for patcher updates");
        Shown += (_, _) => _ = WatchUpdates();
        FormClosed += (_, _) => updateStop.Cancel();
#endif
        UpdateCaption("Check for updates");
        updateButton.Click += async (_, _) =>
        {
            if (busy || checkingUpdate || installingUpdate) return;
            if (available == null) await CheckUpdate(true);
            if (available != null && !busy && !updateStop.IsCancellationRequested) await ConfirmUpdate(available);
        };
    }

    void UpdateCaption(string text, int orange = 0)
    {
        updateButton.Orange = orange;
#if LINUX
        updateButton.Content = text;
        AutomationProperties.SetName(updateButton, text);
        updateButton.InvalidateVisual();
#else
        updateButton.Text = updateButton.AccessibleName = text;
        updateButton.Invalidate();
#endif
    }

    async Task WatchUpdates()
    {
        try
        {
            while (!updateStop.IsCancellationRequested)
            {
                await CheckUpdate(false);
                await Task.Delay(TimeSpan.FromHours(6), updateStop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }

    async Task CheckUpdate(bool manual)
    {
        if (checkingUpdate || installingUpdate || updateStop.IsCancellationRequested) return;
        checkingUpdate = true;
        if (available == null) UpdateCaption("Checking…");
        try
        {
            var next = await PatcherRelease.Latest(Version, updateStop.Token);
            if (updateStop.IsCancellationRequested) return;
            bool changed = next != null && next.Version != available?.Version;
            available = next;
            if (next == null)
            {
                UpdateCaption("Check for updates");
                if (manual) Status($"Patcher {Version} is up to date.");
            }
            else if (changed)
            {
                Log($"Patcher {next.Version} is available on GitHub.");
                blinkCount = 10;
                _ = FlashUpdate(next.Version);
            }
        }
        catch (Exception e)
        {
            if (updateStop.IsCancellationRequested) return;
            if (available == null) UpdateCaption("Check for updates");
            string detail = e is OperationCanceledException ? "GitHub took too long to respond." : e.Message;
            if (manual) Status("Update check failed. " + detail);
            else Log("Update check failed. " + detail, "Update");
        }
        finally { checkingUpdate = false; }
    }

    async Task FlashUpdate(System.Version version)
    {
        try
        {
            while (available?.Version == version && blinkCount > 0 && !updateStop.IsCancellationRequested)
            {
                UpdateCaption($"Update {version}", blinkCount-- % 2 == 0 ? 2 : 1);
                await Task.Delay(650, updateStop.Token);
            }
            if (available?.Version == version && !installingUpdate && !updateStop.IsCancellationRequested)
                UpdateCaption($"Update {version}", 2);
        }
        catch (OperationCanceledException) { }
    }

    async Task ConfirmUpdate(PatcherRelease release)
    {
        if (installingUpdate || busy) return;
        blinkCount = 0;
        UpdateCaption($"Update {release.Version}", 2);
        if (session != null) { Status("Close your launcher session before updating the patcher."); return; }
        if ((message.Text ?? "").Trim() != DiscordMessage.Load()) { Status("Save or clear your Discord message first."); return; }
        installingUpdate = true;
        bool restart = false;
        try
        {
            string action = release.Kind == UpdateKind.Arch
                ? "Download the verified Arch package? You’ll get the pacman command to install it."
                : "Download and verify the update, then restart the patcher? Your current patcher will be kept as a backup.";
            string prompt = $"Mimi’s Americas Launcher Patcher\n{Version} → {release.Version}  ({release.Size / 1048576d:0.0} MB)\n\n{action}\n\nThis leaves the launcher and your saves alone.";
#if LINUX
            if (!await Dialog.Ask(this, prompt, "Update patcher")) return;
#else
            if (MessageBox.Show(this, prompt, "Update patcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
#endif
            Busy(true);
            UpdateCaption("Downloading…", 1);
            Status($"Downloading patcher {release.Version} from GitHub…");
            var progress = new Progress<int>(value =>
            {
                if (installingUpdate && !updateStop.IsCancellationRequested)
                    UpdateCaption(value == 100 ? "Verifying…" : $"Updating {value}%", 1);
            });
            string? package = await Task.Run(() => release.Install(progress, updateStop.Token));
            restart = package == null;
#if LINUX
            if (package != null)
            {
                string command = "sudo pacman -U '" + package.Replace("'", "'\\''") + "'";
                Status("Package verified. Close the patcher and run the command in the Log tab.");
                Log(command);
                if (await Dialog.Ask(this, $"Close the patcher, then run this in a terminal before rebooting.\n\n{command}\n\nCopy command to clipboard?", "Install Arch update")
                    && Clipboard != null) await Clipboard.SetTextAsync(command);
            }
#endif
        }
        catch (Exception e)
        {
            string detail = e is OperationCanceledException ? "Download timed out." : e.Message;
            Status("Patcher update failed. " + detail);
        }
        finally
        {
            installingUpdate = false;
            if (busy) Busy(false);
            UpdateCaption($"Update {release.Version}", 2);
        }
        if (restart) Close();
    }
}
