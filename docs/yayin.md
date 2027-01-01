# Yayın ve uyumluluk

## Windows

`tools/dev/Build-Windows.ps1 -Version 0.1.0` komutu Velopack kurucusunu ve güncelleme dosyalarını üretir. `releases/Windows/output` içindeki kurucu, tam paket ve `releases.win.json` dosyasını aynı GitHub Release'e yükleyin. Sürüm etiketini `v0.1.0` olarak oluşturun. Önceki çıktılar varsa betik onları korumak için durur.

Kökteki `Kurulum.cmd` kurucuyu açar. Velopack ilk kurulumda `VeyraUI` kısayolunu oluşturur ve kaldırmada temizler. Güncellemede silinmiş masaüstü kısayolu yeniden oluşturulmaz. Kurucuyu dağıtırken `output` dizinini de sağlayın.

## Microsoft Store

Partner Center'da uygulama kimliğini ayırın. Paket adı, yayıncı ve yayıncı görünen adını `releases/MicrosoftStore/packaging/identity.json` içine yazın. `configured` değerini `true` yapın.

```powershell
.\tools\dev\Build-Store.ps1 -Version 0.1.0.0
```

Betik SDK BuildTools paketini indirir, ayrı Store derlemesini oluşturur ve MakeAppx ile MSIX paketler. Store sürüm numarasının son bileşeni sıfır olmalıdır. `-LocalTest` örnek kimlikle imzasız deneme paketi üretir. Yerel kurulum için güvenilir test sertifikası gerekir. İsteğe bağlı `-CertificateThumbprint` sertifika deposundaki sertifikayla imzalar. Store başvurusu için Partner Center'ın istediği kimlik ve paket doğrulamasını tamamlayın.

Manifest tam güvenli masaüstü uygulaması ve internet erişimi bildirir. Store sürümünde HKCU Run kaydı oluşturulmaz, uygulama içi güncelleme ve dış tanıma listesi indirme kapalıdır. Kullanıcı rapor göndermeye devam edebilir. Windows paketli uygulamanın kısayollarını yönetir.

Yerel veri `VeyraUI/Data` altında tutulur. Paketli uygulamalarda Windows dosya ve kayıt defteri yönlendirmesi uygulayabilir. Store öncesi temiz bir Windows ortamında veri yazma, masaüstü erişimi, klasör simgeleri, geri alma ve kaldırmayı sınayın.

[Microsoft MSIX bileşenleri](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-manual-conversion)

## Önceki veriler ve protokoller

Eski veri dizini otomatik silinmez. Geçiş için önce uygulamaları kapatıp `tools/dev/Migrate-LegacyData.ps1` çalıştırın. Betik mevcut hedefin üzerine yazmaz.

Aktif Google rapor hizmeti eski rapor biçimini beklediği için `LegacyCompatibility.cs` bu biçimi korur. Eski ayar ve kural arşivleri okunabilir. Eski imzalı paketler önceki imza bağlamıyla da doğrulanır. Eski klasör simgeleri tanınır. Google Apps Script örneği her iki rapor biçimini kabul eder. Bu uyumluluk tanımları eski kurulumlarla veri alışverişi içindir.

## Gizlilik

Aktif rapor ve güncelleme adresleri orijinal arşivden korunmuştur. Rapor hizmeti çalışır durumdadır ve gönderim kullanıcı onayı ister. Çatallanan projeler kendi hizmet adreslerini kullanmalıdır. Apps Script günlük sınırı önbelleğe dayanır ve kesin bir kötüye kullanım sınırı sağlamaz.
