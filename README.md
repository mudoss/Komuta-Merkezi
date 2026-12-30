# Komuta Merkezi

Komuta Merkezi; GPU izleme, AMD ayarları, oyun içi OSD ve FPS sınırlayıcıyı tek programda toplayan bir araçtır.

## Ne İşe Yarar
Komuta Merkezi; işlemci ve ekran kartı kullanımını, sıcaklıkları ve bellek değerlerini izler; AMD kartlarda hız, voltaj ve fan ayarlarını yapar; oyun sırasında ekranın üstünde performans katmanı (OSD) gösterir ve kare hızını sınırlar.

---

## Program Özellikleri

- **📊 Donanım izleme**: GPU, CPU, VRAM ve sıcaklık değerleri.
- **⚡ AMD ayarları**: saat hızı, voltaj ve fan eğrisini ince ayar.
- **🖥️ Oyun içi OSD**: oyun oynarken gerçek zamanlı performans katmanı.
- **⏱️ FPS sınırlayıcı**: daha akıcı oyun için kare hızını sınırlayın.
- **🎛️ Profiller ve güvenli uygulama**: GPU profillerini kaydedip uygulayın; bir ayar uygulanamazsa önceki ayarlar geri yüklenir.
- **🧩 OSD düzenleyici**: kendi katmanınızı tasarlayın — hangi değerler, hangi renk ve konumda — ve canlı önizleyin.
- **🎮 Genel kısayollar**: oyundayken OSD'yi ya da FPS sınırlayıcıyı açıp kapatın (varsayılan: `Home` = OSD, `End` = FPS sınırlayıcı); her kısayol Ayarlar'dan değiştirilebilir.
- **🖥️ Birçok oyunda çalışır**: OSD ve sınırlayıcı Vulkan, DirectX 12, DirectX 11 ve OpenGL oyunlarını destekler; OSD ile FPS sınırlayıcı birbirinden bağımsızdır.
- **🌐 Türkçe ve İngilizce**, tepsi simgesi ve koyu arayüz.

---

## Ekran Görüntüleri

![Pano](docs/screenshots/dashboard.png)

![OSD düzenleyici](docs/screenshots/osd-editor.png)

![Ayarlar](docs/screenshots/settings.png)

![Kurulum](installer/wizard-side.png)

---

## Nasıl Kullanılır

1. Komuta Merkezi'ni açıp donanım değerlerinizi izleyin.
2. Performans ayarlarını yapın ya da oyuna girmeden önce OSD'yi açın.

---

## İndirme ve Kurulum

1. [Releases](https://github.com/mudoss/Komuta-Merkezi/releases) sayfasından `KomutaMerkezi-Setup-1.0.0.exe` indirip çalıştırın (yönetici izni gerekir); `KomutaMerkezi.exe` taşınabilir sürümdür.
2. Kurulum, CPU sıcaklığı, gücü ve hızları için gereken **PawnIO** sensör sürücüsünü sessizce kurar. Bu sürücü olmadan CPU sıcaklığı ve gücü görünmeyebilir.
3. 64 bit Windows 10 veya 11 gerekir. AMD ayarları desteklenen bir AMD ekran kartı / sürücüsü ister; izleme NVIDIA ile de çalışır.
4. Windows sürücüyü sizin bilgisayarınızda engelliyorsa `sertifikaya-guven.bat` dosyasını bir kez yönetici olarak çalıştırın.

---

## Lisans

Komuta Merkezi **PolyForm Noncommercial License 1.0.0** ile lisanslıdır — bkz. [LICENSE](LICENSE) veya <https://polyformproject.org/licenses/noncommercial/1.0.0>.

- **İzin verilen:** kişisel ve diğer ticari olmayan kullanım (inceleme, hobi projeleri, özel eğlence, araştırma, ticari olmayan kuruluşlar).
- **Yasak:** ticari kullanım, ticari dağıtım ve programın satılması.

Copyright (c) 2026 mudoss. Ticari lisans için yazarla iletişime geçin.
