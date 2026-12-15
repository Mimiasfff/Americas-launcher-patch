using AmericasLauncher.Services;
using System.Diagnostics;

namespace Mimi;

sealed partial class Patcher
{
    bool catalogLoaded;
    Button reloadMods = null!;
    Label modCount = null!;
    Action<IReadOnlyList<ModListing>> showMods = null!;

    async Task LoadMods()
    {
        if (!reloadMods.Enabled) return;
        reloadMods.Enabled = false;
        reloadMods.Text = "Loading…";
        if (!catalogLoaded) modCount.Text = "Contacting Portwatch…";
        try
        {
            var entries = await ModCatalog.LoadAsync(updateStop.Token);
            if (IsDisposed) return;
            showMods(entries);
            catalogLoaded = true;
            Log($"Loaded {entries.Count} mods from {ModCatalog.Site}.");
        }
        catch (Exception e)
        {
            if (IsDisposed || updateStop.IsCancellationRequested) return;
            modCount.Text = catalogLoaded ? "Refresh failed. Showing the last list." : "Could not load mods. Try Refresh.";
            Log(e.Message, "Portwatch");
        }
        finally
        {
            if (!IsDisposed) { reloadMods.Enabled = true; reloadMods.Text = "Refresh"; }
        }
    }

    void AddModsPage(bool mine)
    {
        var search = Field(Controls, "", "Search mods", 30, 175, 288);
        search.PlaceholderText = "Search mods, creators or runners";
        search.MaxLength = 150;
        var category = new ComboBox { Bounds = new(327, 179, 166, 26), Font = Face(13),
            DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Mod category", ForeColor = ink };
        Controls.Add(category);
        var reset = ActionButton(mine ? "Clear filters" : "Refresh", 502, 175, 108, 31);
        var list = new ListBox { Bounds = new(30, 214, 580, 101), IntegralHeight = false, Font = Face(14),
            BorderStyle = BorderStyle.FixedSingle, ForeColor = ink, AccessibleName = mine ? "Mimi's Mods" : "Portwatch mods" };
        Controls.Add(list);
        var count = Line("", 30, 317, 580, 24, 12);
        var title = Line("", 30, 396, 580, 24, 15, true);
        title.ForeColor = berry;
        title.AutoEllipsis = true;
        var meta = Line("", 30, 422, 580, 22, 12, true);
        meta.AutoEllipsis = true;
        var summary = new TextBox { Bounds = new(33, 449, 576, 70), Multiline = true, ReadOnly = true,
            BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = ink, Font = Face(13),
            ScrollBars = ScrollBars.Vertical, AccessibleName = "Mod description" };
        Controls.Add(summary);
        var review = ActionButton(mine ? "Get latest release on GitHub" : "Review in Americas Launcher", 18, 595, 604, 43);
        var guide = ActionButton(mine ? "Installation guide" : "Mod guide", 18, 647, 296, 34, true);
        var source = ActionButton(mine ? "GitHub project" : "Portwatch website", 326, 647, 296, 34, true);
        var entries = Array.Empty<ModListing>();
        bool updating = false;
        ModListing? Selected() => list.SelectedItem as ModListing;

        void Details()
        {
            if (updating) return;
            var mod = Selected();
            review.Enabled = guide.Enabled = mod != null;
            source.Enabled = !mine || mod != null;
            title.Text = mod == null ? "" : mod.Name + (mod.Version.Length > 0 ? "  ·  " + mod.Version : "");
            meta.Text = mod == null ? "" : string.Join("  ·  ", new[] { mod.Category, "@" + mod.Repo.Split('/')[0], mod.Windows }.Where(s => s != ""));
            tip.SetToolTip(meta, meta.Text);
            summary.Text = mod?.Summary ?? "";
            if (!mine) guide.Text = mod is { HasGuide: false } ? "Project README" : "Mod guide";
        }

        void Filter()
        {
            if (updating) return;
            var previous = Selected()?.Id;
            var term = search.Text.Trim();
            var rows = entries.Where(m => (category.SelectedIndex <= 0 || category.Text == m.Category)
                && m.Matches(term)).ToArray();
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(rows);
            if (rows.Length > 0) list.SelectedIndex = Math.Max(0, Array.FindIndex(rows, m => m.Id == previous));
            list.EndUpdate();
            if (entries.Length == 0) return;
            count.Text = rows.Length == 0 ? "No matching mods. Try another search or category."
                : $"{rows.Length} of {entries.Length}  ·  " + (mine ? "Mimi’s collection" : "portwatchvi.com/mods");
            Details();
        }

        void Populate(IReadOnlyList<ModListing> mods)
        {
            updating = true;
            entries = mods.ToArray();
            var previous = category.Text;
            category.Items.Clear();
            category.Items.Add("All categories");
            category.Items.AddRange(entries.Select(m => m.Category).Distinct().Order().ToArray());
            category.SelectedIndex = Math.Max(0, category.Items.IndexOf(previous));
            updating = false;
            Filter();
        }

        search.TextChanged += (_, _) => Filter();
        category.SelectedIndexChanged += (_, _) => Filter();
        list.SelectedIndexChanged += (_, _) => Details();
        review.Click += async (_, _) => {
            if (Selected() is not { } mod) return;
            if (mine) OpenModLink(mod.Releases);
            else await StartLauncher(false, mod.Id);
        };
        guide.Click += (_, _) => OpenModLink(Selected()?.Guide);
        source.Click += (_, _) => OpenModLink(mine ? Selected()?.Project : ModCatalog.Site);
        if (mine)
        {
            Populate(ModCatalog.MimiMods);
            reset.Click += (_, _) => { search.Clear(); category.SelectedIndex = 0; };
        }
        else
        {
            reloadMods = reset;
            modCount = count;
            showMods = Populate;
            reset.Click += async (_, _) => await LoadMods();
            Populate([]);
            Details();
        }
    }

    void OpenModLink(string? url)
    {
        if (url == null) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            Log("Opened " + url);
        }
        catch (Exception e) { Fail(e); }
    }
}
