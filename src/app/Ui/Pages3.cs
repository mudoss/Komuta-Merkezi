using System.Windows;
using System.Windows.Controls;
using GpuKontrol.Core;
using GpuKontrol.Gpu;
using GpuKontrol.Settings;
using Microsoft.Win32;

namespace GpuKontrol;

/// <summary>GPU profil listesi (Ayarlar sayfasında): yeni, kopyala, sil, içe/dışa aktar. Profiller elle yönetilir; otomatik oluşturma/geçiş yoktur.</summary>
public sealed class ProfilesPanel : UserControl
{
    readonly StackPanel _list = new();
    public ProfilesPanel()
    {
        bool tr = Loc.Lang == "tr";
        var top = Ui.Ui.Row(Ui.Ui.Btn(tr ? "Yeni" : "New", () => Add(new GpuProfile { Name = Unique(tr ? "Profil" : "Profile") })),
            Ui.Ui.Btn(tr ? "Kopyala" : "Duplicate", Duplicate), Ui.Ui.Btn(Loc.T("common.import"), Import), Ui.Ui.Btn(Loc.T("common.export"), Export),
            Ui.Ui.Btn(tr ? "Yedek klasörü" : "Backups folder", () => { Directory.CreateDirectory(Path.Combine(AppSettings.Dir, "backups")); System.Diagnostics.Process.Start("explorer.exe", Path.Combine(AppSettings.Dir, "backups")); }));
        _list.Margin = new Thickness(0, 6, 0, 0);
        Content = Ui.Ui.Col(top, _list);
        Build();
    }
    static string Unique(string b) { string n = b; int k = 2; while (App.Settings.GpuProfiles.Any(x => x.Name == n)) n = $"{b} {k++}"; return n; }
    void Add(GpuProfile p) { App.Settings.GpuProfiles.Add(p); App.Settings.ActiveGpuProfile = p.Name; App.Settings.Save(); Build(); }
    GpuProfile? Sel => App.Settings.GpuProfiles.FirstOrDefault(x => x.Name == App.Settings.ActiveGpuProfile);
    void Duplicate() { if (Sel is { } p) { var c = AppSettings_Clone(p); c.Name = Unique(p.Name); c.Disabled = false; c.DisabledReason = null; Add(c); } }
    static GpuProfile AppSettings_Clone(GpuProfile p) => System.Text.Json.JsonSerializer.Deserialize<GpuProfile>(System.Text.Json.JsonSerializer.Serialize(p))!;
    void Export() { if (Sel is not { } p) return; var d = new SaveFileDialog { Filter = Loc.Lang == "tr" ? "GPU profili (*.gpu.json)|*.gpu.json" : "GPU profile (*.gpu.json)|*.gpu.json", FileName = p.Name + ".gpu.json" }; if (d.ShowDialog() == true) AppSettings.Export(d.FileName, p); }
    void Import()
    {
        var d = new OpenFileDialog { Filter = Loc.Lang == "tr" ? "GPU profili (*.json)|*.json" : "GPU profile (*.json)|*.json" }; if (d.ShowDialog() != true) return;
        try { var p = AppSettings.Import<GpuProfile>(d.FileName) ?? throw new InvalidDataException(); p.Name = Unique(p.Name); p.Disabled = false; Add(p); }
        catch (Exception e) { App.Log.Error("Profil içe aktarma", e); Ui.Dialog.Show(Loc.Lang == "tr" ? "Geçersiz profil dosyası." : "Invalid profile file."); }
    }
    void Build()
    {
        _list.Children.Clear();
        bool tr = Loc.Lang == "tr";
        foreach (var p in App.Settings.GpuProfiles.ToList())
        {
            var pp = p; bool act = p.Name == App.Settings.ActiveGpuProfile;
            var name = Ui.Ui.Text((act ? "● " : "○ ") + p.Name + (p.Disabled ? (tr ? "  (devre dışı)" : "  (disabled)") : ""), 13);
            var sel = Ui.Ui.Btn(tr ? "Seç" : "Select", () => { App.Settings.ActiveGpuProfile = pp.Name; App.Settings.Save(); Build(); });
            var del = Ui.Ui.Btn(Loc.T("common.delete"), () => { App.Settings.GpuProfiles.Remove(pp); if (App.Settings.ActiveGpuProfile == pp.Name) App.Settings.ActiveGpuProfile = null; App.Settings.Save(); Build(); });
            sel.MinWidth = 78; del.MinWidth = 78; sel.HorizontalContentAlignment = HorizontalAlignment.Center; del.HorizontalContentAlignment = HorizontalAlignment.Center;
            sel.Margin = new Thickness(10, 0, 8, 0); del.Margin = new Thickness(0);
            var row = new Grid { MinHeight = 32, Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(sel, 1); Grid.SetColumn(del, 2);
            row.Children.Add(name); row.Children.Add(sel); row.Children.Add(del);
            _list.Children.Add(row);
        }
    }
}
