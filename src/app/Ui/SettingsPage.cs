using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GpuKontrol.Core;
using GpuKontrol.Settings;

namespace GpuKontrol;

public sealed class SettingsPage : UserControl
{
    readonly TextBlock _status = Ui.Ui.Text("", 12, true);

    public SettingsPage()
    {
        var s = App.Settings; bool tr = Loc.Lang == "tr";
        _status.Margin = new Thickness(0, 6, 0, 0);

        // ---- Görünüm ----
        var styleNames = new[] { tr ? "Otomatik (Windows sürümüne göre)" : "Automatic (by Windows version)", tr ? "Windows 10 (köşeli)" : "Windows 10 (sharp corners)", tr ? "Windows 11 (yumuşak köşeler)" : "Windows 11 (soft corners)" };
        var styleKeys = new[] { "auto", "win10", "win11" };
        var langNames = new[] { tr ? "Otomatik (sistem dili)" : "Automatic (system language)", "Türkçe", "English" };
        var langKeys = new[] { "auto", "tr", "en" };
        var look = Ui.Ui.Group(tr ? "Görünüm" : "Appearance", "\uE790",
            Ui.Ui.SettingRow(tr ? "Tema stili" : "Theme style", tr ? "İki stil arasındaki fark köşelerin keskin ya da yumuşak olmasıdır" : "The difference is sharp versus soft corners",
                Ui.Ui.Combo(styleNames, styleNames[Math.Max(0, Array.IndexOf(styleKeys, s.ThemeStyle))], v => { s.ThemeStyle = styleKeys[Array.IndexOf(styleNames, v)]; s.Save(); App.ApplyTheme(); }, 260)),
            Ui.Ui.SettingRow(tr ? "Dil" : "Language", tr ? "Otomatik seçeneği Windows'un dilini izler" : "Automatic follows the Windows language",
                Ui.Ui.Combo(langNames, langNames[Math.Max(0, Array.IndexOf(langKeys, s.Language))], v => { s.Language = langKeys[Array.IndexOf(langNames, v)]; s.Save(); Loc.Set(s.Language); }, 260)),
            Ui.Ui.SettingRow(tr ? "Vurgu rengi" : "Accent color", tr ? "Windows'un vurgu renginden alınır, sistemde değişince kendiliğinden güncellenir" : "Taken from Windows; updates automatically when it changes",
                Ui.Ui.Round(new Border { Width = 260, Height = 26, Background = Ui.Ui.B("Accent") }, "RadiusSm")));

        // ---- Başlangıç ----
        var start = Ui.Ui.Group(tr ? "Başlangıç" : "Startup", "\uE7E8",
            Ui.Ui.SettingRow(tr ? "Windows ile başlat" : "Start with Windows", tr ? "Yönetici hakkıyla, UAC sormadan" : "Elevated, without a UAC prompt", Ui.Ui.Check("", s.StartWithWindows, v => { s.StartWithWindows = v; s.Save(); _status.Text = StartupTask.Set(v); })),
            Ui.Ui.SettingRow(tr ? "Simge durumunda başlat" : "Start minimized", null, Ui.Ui.Check("", s.StartMinimized, v => { s.StartMinimized = v; s.Save(); })),
            Ui.Ui.SettingRow(tr ? "Kapatınca tepsiye küçült" : "Minimize to tray on close", null, Ui.Ui.Check("", s.MinimizeToTray, v => { s.MinimizeToTray = v; s.Save(); })));

        // GPU profilini açılışta uygulama (yalnızca ayar yapılabilen AMD kartlarda görünür)
        if (App.Gpu.Count > 0)
        {
            var apply = Ui.Ui.Check("", s.StartupGpuProfile != null, _ => { });
            apply.Click += (_, _) =>
            {
                if (apply.IsChecked == true)
                {
                    var p = s.GpuProfiles.FirstOrDefault(g => g.Name == s.ActiveGpuProfile) ?? s.GpuProfiles.FirstOrDefault();
                    if (p == null) { apply.IsChecked = false; return; }
                    var r = App.Gpu.EnableStartup(p);
                    if (!r.Success) { apply.IsChecked = false; _status.Text = r.Message; return; }
                    s.StartupGpuProfile = p.Name; _status.Text = tr ? $"\"{p.Name}\" Windows açılışında uygulanacak." : $"\"{p.Name}\" will apply at startup.";
                }
                else { App.Gpu.SetStartupProfile(null); s.StartupGpuProfile = null; _status.Text = tr ? "Açılışta GPU ayarı uygulanmayacak." : "No GPU settings will apply at startup."; }
                s.Save(); Actions.Notify();
            };
            start.Children.Add(Ui.Ui.SettingRow(tr ? "GPU ayarını açılışta uygula" : "Apply GPU tuning at startup", tr ? "Seçili profil Windows açılışında uygulanır" : "The selected profile is applied when Windows starts", apply));
        }

        // ---- Kısayollar ----
        var names = new Dictionary<string, string>
        {
            ["ToggleOsd"] = tr ? "OSD aç/kapat" : "Toggle OSD", ["ToggleLimiter"] = tr ? "FPS sınırlayıcı aç/kapat" : "Toggle FPS limiter",
            ["NextOsdLayout"] = tr ? "Sonraki OSD düzeni" : "Next OSD layout"
        };
        var hint = Ui.Ui.Text(tr ? "Örnek: Home, End, Ctrl+Alt+O" : "Examples: Home, End, Ctrl+Alt+O", 12, true);
        hint.Margin = new Thickness(0, 0, 0, 4);
        var keyItems = new List<UIElement> { hint };
        foreach (var key in s.Hotkeys.Keys.Where(x => x != "NextFpsPreset").ToList())
        {
            string k = key;
            keyItems.Add(Ui.Ui.SettingRow(names.GetValueOrDefault(k, k), null, Ui.Ui.Input(s.Hotkeys[k], v => { s.Hotkeys[k] = v; s.Save(); (Application.Current.MainWindow as MainWindow)?.ReloadHotkeys(); }, 160)));
        }
        var keys = Ui.Ui.Group(tr ? "Global kısayollar" : "Global hotkeys", "\uE765", keyItems.ToArray());

        // ---- Oyuna elle bağlanma (pencereli oyunlar için) ----
        var procs = new ComboBox { Width = 320, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        void Refresh() => procs.ItemsSource = Process.GetProcesses().Where(p => p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId).OrderBy(p => p.ProcessName)
            .Select(p => new ProcItem(p.Id, $"{p.ProcessName}  (PID {p.Id})  {p.MainWindowTitle}")).ToList();
        Refresh(); procs.DropDownOpened += (_, _) => Refresh();
        var game = Ui.Ui.Group(tr ? "Oyuna bağlanma" : "Game attach", "\uE7FC",
            Ui.Ui.Text(tr ? "OSD veya sınırlayıcı açıkken oyunlar kendiliğinden algılanır. Algılanmayan oyun için buradan bağlan." : "Games are detected automatically while the OSD or limiter is on. Attach undetected games here.", 12, true),
            Ui.Ui.Row(procs, Ui.Ui.Btn(tr ? "Bağlan" : "Attach", async () =>
            { if (procs.SelectedItem is ProcItem item) _status.Text = await Task.Run(() => GameAttach.Attach(item.Pid)); })));

        // ---- Hariç tutulan programlar ----
        var list = new StackPanel();
        void ShowExcluded()
        {
            list.Children.Clear();
            foreach (var name in s.ExcludedPrograms.ToList())
                list.Children.Add(Ui.Ui.SettingRow(name, null, Ui.Ui.Btn(tr ? "Kaldır" : "Remove", () =>
                { s.ExcludedPrograms.Remove(name); App.Link.SetExcluded(s.ExcludedPrograms); s.Save(); ShowExcluded(); })));
        }
        ShowExcluded();
        var excluded = Ui.Ui.Group(tr ? "Hariç tutulan programlar" : "Excluded programs", "\uE711",
            Ui.Ui.Text(tr ? "Bu programlarda OSD ve FPS sınırlayıcı hiç çalışmaz. Açık olan bir programı ekledikten sonra onu yeniden başlatın." : "The OSD and FPS limiter never run in these programs. Restart a program that is already open after adding it.", 12, true),
            list,
            Ui.Ui.Row(Ui.Ui.Btn(tr ? "Program ekle" : "Add program", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "EXE|*.exe", CheckFileExists = true };
                if (dlg.ShowDialog() != true) return;
                string name = Path.GetFileName(dlg.FileName);
                if (s.ExcludedPrograms.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
                s.ExcludedPrograms.Add(name);
                if (!App.Link.SetExcluded(s.ExcludedPrograms)) { s.ExcludedPrograms.Remove(name); _status.Text = tr ? "Liste dolu." : "The list is full."; return; }
                s.Save(); ShowExcluded();
            })));
        _status.TextWrapping = TextWrapping.Wrap;

        // ---- Bakım ----
        var tools = Ui.Ui.Group(tr ? "Bakım" : "Maintenance", "\uE713", Ui.Ui.Row(
            Ui.Ui.Btn(tr ? "Günlük dosyasını aç" : "Open log", () => Process.Start(new ProcessStartInfo(App.Log.Path_) { UseShellExecute = true })),
            Ui.Ui.Btn(tr ? "Tüm ayarları sıfırla" : "Reset all settings", Reset)), _status);

        // ---- GPU profilleri (eski Profiller sekmesi buraya taşındı) ----
        var profiles = Ui.Ui.Section(tr ? "GPU profilleri" : "GPU profiles", "\uE8FD", new ProfilesPanel());

        // İki eşit sütun: kartlar aynı hizada başlar ve biter; profiller tam genişlikte altındadır
        Content = new Ui.ScrollHint(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = Ui.Ui.Col(Ui.Ui.PageHeader(Loc.T("nav.settings"), tr ? "Görünüm, başlangıç, kısayollar ve profiller" : "Appearance, startup, hotkeys and profiles"),
                Ui.Ui.Pair(Ui.Ui.Card(Ui.Ui.Groups(look, start)), Ui.Ui.Card(Ui.Ui.Groups(keys, game, excluded, tools))), profiles) }, "Bg");
    }

    sealed record ProcItem(int Pid, string Text) { public override string ToString() => Text; }

    void Reset()
    {
        if (Ui.Dialog.Show(Loc.Lang == "tr" ? "Uygulama ayarları (OSD düzenleri, profiller, kısayollar) varsayılana dönecek. GPU donanım ayarlarına dokunulmaz. Devam?" : "App settings (OSD layouts, profiles, hotkeys) will reset. GPU hardware settings are untouched. Continue?", Loc.T("app.title"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        var fresh = new AppSettings(); fresh.Save();   // eski dosya otomatik yedeklenir
        App.SkipSaveOnExit = true; Ui.Dialog.Show(Loc.Lang == "tr" ? "Ayarlar sıfırlandı. Uygulamayı yeniden başlatın." : "Settings reset. Please restart the app.");
    }
}
