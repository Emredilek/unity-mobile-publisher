# Unity Mobile Publisher ile ilk derleme

Bu sürüm önizleme aşamasında. Yerel derleme için GitHub veya mağaza hesabı gerekmiyor. İmza kontrolü ve test kanalına yükleme için ayrı bir gizli depo gerekiyor.

## Kurulum

1. [Unity paketini indir](https://github.com/Emredilek/unity-mobile-publisher/releases/download/v0.1.0/com.emredilek.mobile-publisher.tgz). Arşivi açmadan sakla.
2. Unity 6 içinde **Window → Package Management → Package Manager** yolunu aç. **+ → Install package from tarball** seçeneğiyle `.tgz` dosyasını seç.
3. **File → Build Profiles** bölümünde kullanacağın mobil hedefi ve sahneleri kontrol et. Araç platformu kendiliğinden değiştirmez.
4. **Tools → Mobile Publisher** penceresini aç. Uygulama kimliğini, sürümü ve derleme numarasını kontrol et.
5. İlk denemede **Local** seçili kalsın. Android'de **Build Android App Bundle**, iOS'ta **Export Xcode project** düğmesine bas. Sonuca **Builds** üzerinden ulaşabilirsin.

**Next**, Unity'deki sayı, bu bilgisayardaki son başarılı derleme ve mevcut çıktı klasörleri arasından en büyük değeri bulup bir artırır. Mağazaya başka bir bilgisayardan yükleme yaptıysan bir sonraki uygun numarayı elle gir. Pazarlama sürümü ayrı bir alandır.

## Windows üzerinden TestFlight ve Google Play

[İş akışı paketinin](https://github.com/Emredilek/unity-mobile-publisher/releases/download/v0.1.0/mobile-publisher-delivery.zip) içeriğini, gizli `.github` klasörü dahil, yalnızca güvendiğin kişilerin erişebildiği **ayrı bir gizli depoya** ekle. [İmza ayarları](https://github.com/Emredilek/unity-mobile-publisher/blob/v0.1.0/Delivery~/README.md) bölümündeki tabloya göre GitHub ortamlarını ve gerekli anahtarları tanımla. Editörün GitHub'a bağlanması için GitHub CLI oturumu veya `UMP_GITHUB_TOKEN` gerekir.

- **Check signing** imza kontrolü için çıktıyı gizli depoya aktarır. Mağazaya yükleme yapmaz. GitHub Actions kullanım ücreti doğabilir.
- **Test upload** onayından sonra iOS çıktısını macOS çalıştırıcısında derleyip TestFlight'a gönderir. Android'de imzalı AAB dosyasını Google Play dahili test kanalına yükler.
- **Reuse last build** aynı pencere açıkken son derlemeyi tekrar kullanır. Sonraki proje değişiklikleri o çıktıya girmez.

Xcode çıktısı oyun kodunu ve varlıkları içerebilir. Herkese açık paket deposuna oyun dosyası, imza anahtarı veya mağaza bilgisi yükleme. Aktarılacak tek dosyanın boyutu 2 GiB altında olmalı. GitHub Actions sonucu ile mağazadaki işleme durumunu ayrıca kontrol et.

Gerçek mağaza hesaplarıyla uçtan uca doğrulama henüz yapılmadı. İlk denemeyi test amaçlı bir uygulamada yap.
