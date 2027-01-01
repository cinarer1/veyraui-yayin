<p align="center">
  <img src="assets/logo/VeyraUI-logo.png" width="96" alt="VeyraUI logosu" />
</p>

<h1 align="center">VeyraUI</h1>

<p align="center">
  Windows masaüstündeki kısayolları tanıyan, kategorilere ayıran ve klasörler halinde düzenleyen açık kaynak WPF uygulaması.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/Lisans-MIT-blue.svg" alt="Lisans: MIT" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows-0078D6.svg" alt="Platform: Windows" />
  <img src="https://img.shields.io/badge/.NET-10-512BD4.svg" alt=".NET 10" />
</p>

<p align="center">
  <img src="assets/logo/VeyraUI-tanitim.png" width="850" alt="VeyraUI arayüzü" />
</p>

Tüm taşıma işlemleri kullanıcı onayıyla yapılır ve gerektiğinde geri alınabilir.

## Özellikler

- Uygulama, oyun ve başlatıcı tanıma
- Kategori ve platform önerileri, önizleme, güvenli taşıma ve geri alma
- Özel klasör simgeleri, yedekleme ve ayar aktarımı
- İsteğe bağlı arka plan izleme ve sistem tepsisi (bildirim alanı) desteği
- Kullanıcı onaylı hata raporlarını Google Apps Script üzerinden gönderme

## Dağıtım Kanalları

| Kanal | Kurulum | Güncelleme |
| --- | --- | --- |
| **Windows** | Velopack kurucusu (`Kurulum.cmd`) ve masaüstü kısayolu | GitHub Releases (uygulama içi) |
| **Microsoft Store** | Tam güvenli (full-trust) MSIX paketi | Microsoft Store |

- Hata raporu gönderimi her iki kanalda da kullanılabilir.
- Microsoft Store sürümünde Velopack ve uygulama içi güncelleme paneli yer almaz; dış tanıma listesi indirme ve kayıt defterinden otomatik başlatma seçenekleri kapalıdır.
- MSIX paketinde kısayolları Windows yönetir.

## Geliştirme ve Test

Gereksinimler: **Windows** ve **.NET SDK 10**. Depo kökündeki `global.json`, SDK `10.0.405` veya uyumlu daha yeni bir sürümü seçer.

```bat
:: Standart Release derlemesi
dotnet build VeyraUI.slnx -c Release

:: Test ve doğrulama betikleri
tools\dev\run-tests.cmd
tools\dev\run-selftest.cmd
tools\dev\update-test.cmd

:: Microsoft Store (MSIX) derlemesi
dotnet build src/VeyraUI.App -c Release -p:StoreBuild=true
```

> **Not:** `update-test.cmd` geçici bir Windows kurulumu oluşturur ve test sonunda kaldırır. Çalıştırmadan önce açık VeyraUI uygulamasını kapatın; önceki bir çalıştırmadan kalan `update-test` klasörü varsa taşıyın.

## Paketleme

### Windows (Velopack)

```powershell
.\tools\dev\Build-Windows.ps1 -Version 0.1.0
```

- Kurulum dosyaları `releases/Windows/output` dizinine yazılır.
- Kök dizindeki `Kurulum.cmd` bu kurucuyu başlatır. Depo kaynak kod olarak indirildiğinde kurucunun önce yukarıdaki betikle üretilmesi gerekir.
- Hazır kurucu dağıtımlarında `Kurulum.cmd` ile `releases/Windows/output` dizinini birlikte paylaşın.

### Microsoft Store (MSIX)

Yerel test paketi üretmek için:

```powershell
.\tools\dev\Build-Store.ps1 -LocalTest
```

Store başvurusu için `releases/MicrosoftStore/packaging/identity.json` dosyasına Partner Center'dan aldığınız paket kimliğini, yayıncıyı ve yayıncı görünen adını girip `configured` değerini `true` yapın. Ardından paketi üretin:

```powershell
.\tools\dev\Build-Store.ps1 -Version 0.1.0.0
```

- Çıktı `releases/MicrosoftStore/output` dizininde oluşturulur.
- Varsayılan paket imzasızdır; yerel kurulum denemeleri için güvenilir bir test sertifikasıyla imzalama gerekir.

## Dizin Yapısı

| Dizin | Açıklama |
| --- | --- |
| `releases/Windows` | Windows yayın çıktıları |
| `releases/MicrosoftStore` | MSIX manifesti, kimlik ayarı ve görseller |
| `src/VeyraUI.App` | WPF masaüstü uygulaması |
| `src/VeyraUI.Core` | Tanıma, planlama ve güvenli işlemler |
| `src/VeyraUI.Presentation` | ViewModel ve sunum katmanı |
| `src/VeyraUI.Storage.Sqlite` | SQLite depolama katmanı |
| `src/VeyraUI.Windows` | Win32 ve Windows entegrasyonları |
| `src/VeyraUI.Cli` | Komut satırı araçları |
| `tests`, `tools` | Testler ve geliştirme/paketleme araçları |

## Yayın ve Gizlilik Notları

- Aktif GitHub ve Google Apps Script adresleri `src/VeyraUI.Core/Packs` altında yer alır. Depoyu fork'layıp kendi sürümünüzü dağıtırsanız bu adresleri ve hata raporlarının gönderildiği hedefi kontrol edip güncelleyin.
- Microsoft Store yayın ayrıntıları ve veri geçişi için [docs/yayin.md](docs/yayin.md) dosyasına bakın.
- Gizlilik ve rapor verilerinin işlenmesi hakkında ayrıntılar [PRIVACY.md](PRIVACY.md) dosyasındadır.

## Katkı ve Lisans

Katkıda bulunmak için değişikliklerinizi ayrı bir dalda (branch) hazırlayın, ilgili testleri çalıştırın ve pull request açın.

Bu proje [MIT Lisansı](LICENSE) ile lisanslanmıştır.
