# 🎧 Kulaklık Bağla — AirPods Bağlantı Merkezi

AirPods'u (ve Beats kulaklıkları) Windows bilgisayara bağlamayı kolaylaştıran Türkçe masaüstü uygulaması.

## ⬇️ İndir

**[En son sürümü indir → Releases](https://github.com/duygusalbilal-cyber/KULAKLIK-BAGLA/releases/latest)**

`KulaklikBagla.exe` dosyasını indirip çift tıklayın. Kurulum gerekmez (Windows 10 / 11, 64-bit).
Windows "bilinmeyen yayımcı" uyarısı verirse **Ek bilgi → Yine de çalıştır**'a basın.

## Ne yapar?

| Bölüm | Özellik |
|---|---|
| 🏠 **Durum** | Bilgisayarda Bluetooth var mı, açık mı kontrol eder; yoksa ne yapılması gerektiğini anlatır. Kapalıysa tek tuşla açar. |
| 📡 **Wi‑Fi Köprüsü** | **Bluetooth'suz dinleme:** bilgisayarın sesi Wi‑Fi üzerinden iPhone'a gider, iPhone da AirPods'a çalar. QR kodu okutup ▶'ye dokunmak yeterli. |
| 🔗 **Bluetooth ile Bağla** | Adım adım eşleştirme rehberi, yakındaki AirPods'u bulur ve eşleştirir. Eşleşmiş AirPods'a bağlanır, sorunlu eşleşmeyi kaldırır. |
| 🔋 **Pil Durumu** | Sol, sağ kulaklık ve kutunun pil yüzdesini, şarj durumunu ve modeli gösterir. |
| 🎧 **Ses Ayarı** | Tek tıkla sesi AirPods'un **yüksek kaliteli** stereo çıkışına alır; ses çıkışı, ses düzeyi ve mikrofon seçimi. |
| 🛠 **Sorun Giderme** | Boğuk ses, ses gelmemesi, kopma, gecikme, iPhone'a geri geçme gibi sorunların çözümleri. |

## 📡 Bluetooth yoksa: Wi‑Fi Köprüsü

AirPods'un kablosu olmadığı için sesi bir cihazın kablosuz göndermesi gerekir. Bilgisayarda Bluetooth yoksa bu işi **iPhone** yapar:

```
Bilgisayar ──(ev Wi‑Fi'ı)──► iPhone (Safari) ──(Bluetooth)──► AirPods
```

1. AirPods iPhone'a bağlı olsun, iPhone ile bilgisayar aynı Wi‑Fi'da olsun.
2. Uygulamada **Wi‑Fi Köprüsü → Köprüyü başlat** (güvenlik duvarı sorarsa **İzin ver**).
3. iPhone kamerasıyla QR kodu okutun, açılan sayfada **▶**'ye dokunun.

Gecikme yaklaşık 0,2–0,4 sn'dir: müzik, video ve yayın için uygundur; hızlı oyunlar için değil.

## Bluetooth ile doğrudan bağlantı

Bilgisayarınızda Bluetooth yoksa (örneğin yalnızca **TP-Link Archer TX20U Plus** gibi Wi‑Fi adaptörü varsa) bir **USB Bluetooth adaptörü (Bluetooth 5.0 veya üstü)** takmanız gerekir. Uygulama bunu açılışta kontrol eder ve sizi yönlendirir.

## 🎙️ Ses kalitesi ipucu

Windows'ta AirPods mikrofonu kullanıldığında kulaklık "Hands-Free" moduna geçer ve ses boğuklaşır. Oyun, müzik ve TikTok canlı yayını için:
- Ses çıkışı: **AirPods (Kulaklık / Stereo)**
- Mikrofon: bilgisayarın veya ayrı bir mikrofon

Uygulamadaki **"AirPods'a geç (en iyi kalite)"** düğmesi bunu otomatik ayarlar.

## Teknik

- C# · .NET 8 · WPF · Windows Bluetooth (WinRT) API'leri · NAudio
- Pil bilgisi, AirPods'un yaydığı Bluetooth LE sinyalinden okunur (topluluk çalışmalarına dayanır; %10'luk adımlarla).
- Her `main` güncellemesinde GitHub Actions uygulamayı derleyip yeni sürümü **Releases**'e koyar.

```
src/KulaklikBagla/
  MainWindow.xaml(.cs)          Arayüz
  Services/BluetoothService.cs  Bluetooth kontrolü, tarama, eşleştirme, bağlanma
  Services/AirPodsBatteryService.cs  Pil okuma
  Services/AudioService.cs      Ses cihazları, varsayılan çıkış
```
