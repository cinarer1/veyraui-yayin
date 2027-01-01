<p align="center"><img src="assets/logo/VeyraUI-logo.png" width="96" alt="VeyraUI logosu"></p>

# VeyraUI

VeyraUI, Windows masaüstündeki kısayolları tanıyan ve klasörler halinde düzenleyen bir WPF uygulamasıdır. Taşımalar kullanıcı onayıyla yapılır ve geri alınabilir.

<p align="center"><img src="assets/logo/VeyraUI-tanitim.png" width="850" alt="VeyraUI arayüzü"></p>

## Özellikler

- Uygulama, oyun ve başlatıcı tanıma
- Kategori ve platform önerileri, önizleme, taşıma ve geri alma
- Klasör simgeleri, yedekleme ve ayar aktarımı
- İsteğe bağlı arka plan izleme ve bildirim alanı
- Kullanıcının onayladığı hata raporlarını Google Apps Script üzerinden gönderme

## Dağıtımlar

| Kanal | Kurulum ve güncelleme |
|---|---|
| Windows | Velopack kurucusu, masaüstü kısayolu ve GitHub Releases güncellemeleri |
| Microsoft Store | Tam güvenli MSIX, Microsoft Store güncellemeleri |

Store derlemesinde Velopack ve uygulama güncelleme paneli bulunmaz. Hata raporu gönderimi iki kanalda da kullanılabilir. Store sürümünde dış tanıma listesi indirme ve kayıt defterinden otomatik başlatma seçenekleri kapalıdır. MSIX kısayollarını Windows yönetir.

## Geliştirme

Windows ve .NET SDK 10 gerekir. `global.json` SDK 10.0.405 veya uyumlu yeni özellik bandını seçer.

```bat
dotnet build VeyraUI.slnx -c Release
tools\dev\run-tests.cmd
tools\dev\run-selftest.cmd
tools\dev\update-test.cmd
dotnet build src/VeyraUI.App -c Release -p:StoreBuild=true
```

Güncelleme testi geçici bir Windows kurulumu oluşturur ve kaldırır. Önce açık VeyraUI uygulamasını kapatın. Önceki test çıktısı varsa `update-test` klasörünü taşıyın.

## Paketleme

```powershell
.\tools\dev\Build-Windows.ps1 -Version 0.1.0
.\tools\dev\Build-Store.ps1 -LocalTest
```

Windows paketi `releases/Windows/output` içine yazılır. Ardından kökteki `Kurulum.cmd` kurucuyu açar. Kaynak depodan indirildiğinde kurucu önce üretilmelidir. Hazır kurucu dağıtımlarında bu dosya ile birlikte `releases/Windows/output` dizinini de verin.

Store başvurusu için Partner Center'daki paket kimliği, yayıncı ve yayıncı görünen adını `releases/MicrosoftStore/packaging/identity.json` içine yazıp `configured` değerini `true` yapın. Sonra `.\tools\dev\Build-Store.ps1 -Version 0.1.0.0` çalıştırın. MSIX çıktısı `releases/MicrosoftStore/output` altındadır. Varsayılan paket imzasızdır. Yerel kurulum için güvenilir bir test sertifikasıyla imzalama gerekir.

## Dizinler

| Dizin | İçerik |
|---|---|
| `releases/Windows` | Windows yayın çıktıları |
| `releases/MicrosoftStore` | MSIX manifesti, kimlik ayarı ve görseller |
| `src/VeyraUI.App` | WPF uygulaması |
| `src/VeyraUI.Core` | Tanıma, planlama ve güvenli işlemler |
| `src/VeyraUI.Presentation` | Görünüm modelleri |
| `src/VeyraUI.Storage.Sqlite` | SQLite depolama |
| `src/VeyraUI.Windows` | Windows bağlantıları |
| `src/VeyraUI.Cli` | Komut satırı araçları |
| `tests`, `tools` | Testler ve geliştirme araçları |

## Yayın ve katkı

Aktif GitHub ve Apps Script adresleri `src/VeyraUI.Core/Packs` altında korunmuştur. Kendi dağıtımınızı çatallarsanız bu adresleri ve raporların kime gittiğini inceleyin. Store ayrıntıları ve veri geçişi için `docs/yayin.md` dosyasına bakın.

Değişiklikleri bir dalda hazırlayın, testleri çalıştırın ve pull request açın. Lisans [MIT](LICENSE), gizlilik açıklaması [PRIVACY.md](PRIVACY.md).
