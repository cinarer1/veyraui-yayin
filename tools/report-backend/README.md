# Hata raporlarını alma (bir kez yapılır)
1. Google Drive'da bir klasör ve boş bir Google Sheets dosyası aç.
2. script.google.com → yeni proje → `Code.gs` içeriğini yapıştır.
3. Proje ayarları → Komut dosyası özellikleri: `FOLDER_ID` (klasör adresindeki kimlik), `SHEET_ID` (tablo adresindeki kimlik).
4. Dağıt → Yeni dağıtım → Web uygulaması → "Şu kullanıcı olarak yürüt: Ben", "Erişimi olanlar: Herkes".
5. `.../exec` ile biten adresi `src/VeyraUI.Core/Packs/report.url` dosyasına yaz ve uygulamayı yeniden derle.

Klasörü ve tabloyu kimseyle paylaşma: raporlarda kullanıcıların yazdıkları ve istersen e-posta adresleri bulunur.
Adres herkese açık olduğu için günlük 100 rapor sınırı vardır.
