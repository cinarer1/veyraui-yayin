# Doğrulama özeti

## Kaynak ve adresler

Başlangıç noktası `VeyraUI (2).zip` arşividir. Güncelleme ve rapor adresleri arşivdeki dosyalarla bayt düzeyinde karşılaştırıldı. İki dosya da değişmeden korundu. Gizli anahtar dosyası, bilinen erişim belirteci veya açık parola deseni taramasında bulgu çıkmadı. Bu tarama tüm olası sırları dışlayamaz.

Eski ad için kaynak taramasında iki uyumluluk konumu kaldı

- `src/VeyraUI.Core/LegacyCompatibility.cs` eski rapor biçimini, imza bağlamını, arşiv biçimlerini, simge önekini ve veri geçişi değerlerini taşır.
- `tools/report-backend/Code.gs` daha önce kurulmuş istemcilerin raporlarını kabul eder.

Etkin rapor hizmeti eski biçimi beklediği için yeni istemci de bu biçimi gönderir. İmzalı paketler eski istemciler için önceki bağlamla imzalanır. Önceki kurulumların verilerini korumak için geçiş betiği ayrı tutulmuştur.

## Windows

Release derlemesi, 221 birim denetimi, 50 Windows self-test, rapor backend testi ve Velopack API derlemesi çalıştırıldı. Geçici Velopack kurulumu ile yerel feed üzerinden 0.0.1 sürümünden 0.0.2 sürümüne güncelleme doğrulandı. Masaüstü kısayolu ilk kurulumda oluştu, silindikten sonra güncellemede geri gelmedi ve kaldırma Başlat menüsü kısayolunu temizledi.

CliCheck ve WinCheck derlemeleri ile geçici bir SQLite veritabanında klasörlerin kapatılıp yeniden açıldıktan sonra korunması da doğrulandı. SelfSim bu disk testi için gerçek SQLite sağlayıcısını kullanır.

GitHub'daki canlı bir sürüme karşı güncelleme ve gerçek Google adresine rapor gönderimi yapılmadı. Bunlar yayın hizmetlerini etkileyebilir.

## Store

`StoreBuild=true` ile ayrı yayımlama ve MakeAppx 10.0.26100.9169 paketlemesi başarılı oldu. Deneme MSIX içeriğinde Velopack dosyası bulunmadığı ve manifest ile görsellerin bulunduğu denetlendi.

Teslim edilen `LocalTest` paketi örnek kimlikle üretilmiştir ve imzasızdır. Partner Center kimliğiyle yeniden paketlenmelidir. Store sertifikasyonu ve imzalı MSIX kurulumu bu ortamda doğrulanmadı.
