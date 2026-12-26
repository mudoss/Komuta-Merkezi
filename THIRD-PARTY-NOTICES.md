# Ucuncu taraf bilesenler

| Bilesen | Kullanim | Lisans |
|---|---|---|
| AMD ADLX SDK (GPUOpen) | AMD GPU ayarlari (`src/native/third_party/ADLX`, kaynak olarak dahil) | MIT (`ADLX/LICENSE`) |
| MinHook 1.3.4 | Oyun ici API kancalari (`third_party/MinHook`) | BSD 2-Clause (`MinHook/LICENSE.txt`) |
| Vulkan-Headers 1.3.290 | Vulkan katmani derlemesi (`third_party/VulkanHeaders`) | Apache-2.0 / MIT (`VulkanHeaders/LICENSE.md`) |
| LibreHardwareMonitorLib 0.9.6 | Sensor okuma (NuGet, derleme sirasinda indirilir) | MPL-2.0 |
| System.Diagnostics.EventLog | Surucu sifirlama olayi okuma (NuGet) | MIT |
| System.Diagnostics.PerformanceCounter | CPU saati yedegi (NuGet) | MIT |
| PawnIO (namazso) | CPU sicaklik/guc/cekirdek saatleri icin sensor surucusu. Resmi kurucu gomuludur; setup sessizce kurar, portable surumde kullanici onayiyla kurulur | PawnIO kendi lisansi |

Notlar:
- Bu proje MSI Afterburner veya RTSS'e ait hicbir dosya, kod ya da arayuz ogesi icermez ve bunlara bagimli degildir.
- LibreHardwareMonitorLib, CPU sensorleri icin kendi (bagimlilik olarak gelen) sensor surucusunu kullanabilir. Dagitimdan once o surumun
  NuGet sayfasindaki lisans ve surucu notlarini kendiniz de dogrulayin.
- NVIDIA NVAPI ve Intel IGCL kullanilmamistir (yeniden dagitim kosullari nedeniyle).

## PawnIO 2.2.0 (namazso)
Resmi kurucu (`src/app/Driver/PawnIO_setup.exe`) degistirilmeden gomuludur. Surucu GPL-2.0-or-later (istisnali); kaynak: https://github.com/namazso/PawnIO ve https://github.com/namazso/PawnIO.Setup
