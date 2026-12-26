using System.Windows.Threading;
using GpuKontrol.Core;

namespace GpuKontrol.Osd;

/// <summary>Seçili düzeni periyodik çizip oyunlara yayınlar. Sayfa açık olmasa da çalışır; FPS sınırlayıcıyla ilgisi yoktur.</summary>
public sealed class OsdService
{
    readonly DispatcherTimer _timer = new();
    readonly LiveOsdValues _live = new(App.Sensors, App.Link);
    public OsdService()
    {
        _timer.Tick += (_, _) => Tick();
        Restart();
        Actions.StateChanged += Tick;   // kısayol/menü: yenileme aralığını beklemeden hemen yayınla
        App.Sensors.Updated += () => { };   // aralık değişimleri için tutucu
    }
    public void Restart() { _timer.Interval = Interval(); _timer.Start(); }
    static TimeSpan Interval() => TimeSpan.FromMilliseconds(Math.Clamp(App.Settings.OsdIntervalMs, 100, 10000));
    void Tick()
    {
        try
        {
            var l = App.Settings.ActiveLayout;
            if (_timer.Interval != Interval()) _timer.Interval = Interval();       // OSD sayfasından değişince hemen geçerli
            App.OsdOut.Publish(App.Settings.OsdEnabled ? OsdRenderer.RenderScene(l, _live, Loc.Lang) : null, OsdRenderer.Atlas, l);
        }
        catch (Exception e) { App.Log.Error("OSD yayını", e); }
    }
}
