# Mimari

```
KomutaMerkezi.exe (C# .NET 8 WPF, x64, yonetici)
 ├─ SensorHub ............ LibreHardwareMonitorLib: dinamik sensorler, gecmis, CSV
 ├─ GameLink ............. Local\GpuKontrol.Shared.v1 (paylasimli bellek): limiter/OSD anahtarlari + kare suresi halkasi (2048 kare)
 ├─ OsdRenderer/Atlas/Publisher  harfleri bir kez atlasa cizer (WPF), dortgen listesini Local\GpuKontrol.Osd.v3'e yazar
 ├─ GpuController ........ GkGpu.dll (ADLX) uzerinden guvenli uygulama/geri alma
 └─ Shell ................ tepsi simgesi, global kisayollar

GkHook64/32.dll (C++, oyuna elle enjekte): MinHook ile
 ├─ DXGI Present/Present1 (DX10/11/12), D3D9 Present/PresentEx/SwapChain::Present, wglSwapBuffers/SwapBuffers
 ├─ Sinirlayici: Present'ten once, yuksek cozunurluklu zamanlayici + kisa dongu beklemesi (QPC). OSD kapaliyken de calisir.
 └─ OSD: atlas + ucgen listesini ekran kartinda cizer, grafik her karede (DX9/10/11, dogrudan DX12, GL sabit hat)
GkInjector64/32.exe .... LoadLibrary ile enjeksiyon; bilinen anti-cheat sureci calisiyorsa reddeder
GkVulkan64/32.dll ...... Vulkan ortuk katmani (vkQueuePresentKHR): OSD (hook/osd_vk.h) + sinirlayici + kare olcumu
GkGpu.dll .............. AMD ADLX uzerinde duz C arayuzu
GkWatchdog.exe ......... bagimsiz kurtarma: --guard <pid>, --boot (gorev zamanlayici, SYSTEM)
```

## Onizleme = oyun
OSD yerlesimi yalnizca `OsdRenderer` icindedir. Onizleme (`Render`) ve oyun (`RenderScene`) ayni yerlesim kodunu kullanir; ayri bir onizleme tasarimi yoktur.

## FPS sinirlayici
Kare suresi Present oncesinde, hedef zaman damgasina kadar beklenerek duzenlenir: uzun kisim `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`
zamanlayicisinda, son ~0,5 ms QPC dongusunde. Gecikmis karelerde "borc biriktirme" yapilmaz. Sinirlayici ve OSD ayri anahtarlardir.
Gercek RTSS ile karsilastirma yapilmamistir.

## OC/UV guvenligi
1. Dogrula (donanim araliklari; kirpma yok) → 2. son kararli ayari `%ProgramData%\GpuKontrol\stable{N}.ini` icine al →
3. `status.ini`'ye `pending=1` yaz, bekciyi baslat (bekci/gorev yoksa uygulama reddedilir) → 4. uygula + geri oku →
5. 20 sn izle (ADLX yaniti, olay 4101, sicaklik) → 6. basari: kararli yap; basarisizlik: geri yukle, profili devre disi birak, bildir.
- Uygulama olurse: bekci `pending` gorurse geri yukler.
- Windows yeniden baslarsa: acilis gorevi `pending`/`bootPending` gorurse once guvenli ayari geri yukler; profili uygulamaz.
- Acilista yalnizca onceden dogrulanmis profil uygulanir ve 90 sn izlenir; takilirsa bir sonraki acilista devre disi birakilir.
