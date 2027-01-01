# VeyraUI gizlilik politikası

VeyraUI kısayolları ve ilgili uygulama bilgilerini yerel olarak işler. Veritabanı, ayarlar, yedekler ve işlem kayıtları varsayılan olarak kullanıcının yerel uygulama verileri altındaki `VeyraUI/Data` dizininde tutulur. Uygulama otomatik kullanım telemetrisi toplamaz.

## Ağ bağlantıları

Windows sürümü, ayar etkinse GitHub üzerinden güncelleme bilgisi denetler. Paket kullanıcı seçimiyle indirilir ve onayla uygulanır. İsteğe bağlı imzalı tanıma listesi de Windows sürümünde kullanıcı isteğiyle GitHub üzerinden alınabilir. Store sürümünde bu indirme akışları kapalıdır. GitHub ve Google hizmetleri IP adresi gibi olağan bağlantı verilerini işleyebilir.

## Hata raporları

Rapor kullanıcı tarafından başlatılır ve gönderimden önce JSON olarak gösterilir. Raporda rastgele kimlik, zaman, uygulama ve işletim sistemi sürümü, açıklama ve isteğe bağlı e-posta bulunur. Tanılama seçilirse dil, bazı ayarlar, sayımlar ve bu çalıştırmadaki son hata iletileri ile yığın izleri eklenir.

Açıklama ve hata metinlerinde dosya yolları, kısayol adları, e-posta adresleri ve geçerli kullanıcı adı için maskeleme uygulanır. Kullanıcının ayrıca yazdığı iletişim e-postası açık olarak eklenir. Maskeleme her kişisel bilgiyi veya sırrı tanımayabilir. Göndermeden önce önizlemeyi inceleyin.

Onaylanan JSON, yapılandırılmış Google Apps Script adresine HTTPS ile gönderilir. Hizmet raporu Google Drive'a kaydeder ve özetini Google Sheets'e ekler. Gönderim başarısız olursa yerel dosyaya kaydetme seçeneği sunulur. Verilerle ilgili sorular için projenin GitHub deposunda kişisel bilgi içermeyen bir iletişim isteği açabilirsiniz.
