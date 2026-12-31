# zAlixoBattery v3.5

Windows'ta sanal pil: sanal/gerçek pil geçişi, AC/DC geçişi, pil yüzdesi ayarı.

- Microsoft'un WDTF "SimulatedBatterySystem" eylemini kullanır (zVirtualBattery ile aynı yöntem).
- WDTF, Microsoft WDK ile gelir; program onu kendisi indirmez.
- İnternete yalnızca "Güncellemeleri denetle"ye basınca bağlanır: GitHub'daki son sürüm numarasını okur, yeni sürüm varsa indirme sayfasını açar. Kendiliğinden indirme veya kurma yoktur.
- Kaynağın tamamı `src/Program.cs`.
- Microsoft'un WDTF dosyaları (MSI/cab) bu depoda yoktur; aşağıdaki "Kurulum paketi" bölümüne bakın.
- Derleme: `build.cmd` → `bin\zAlixoBattery.exe` (yönetici olarak açılır).
- Loglar: `C:\ProgramData\zAlixoBattery`
- İkon: `src\zalixo.ico` (16–256 px), `ikon-olustur.ps1` ile koddan üretilir; exe'ye gömülür.

## Mavi ekran riskine karşı önlemler (Fable 5.2 incelemesi)
1. Windows kapanırken/yeniden başlarken otomatik gerçek pile dönüş.
2. Sanal pil açıkken açılışta SYSTEM olarak çalışan `zAlixoBattery.exe /restore` görevi (Görev Zamanlayıcı → zAlixoBattery\GeriDonus).
3. Program kapanınca her zaman gerçek pile dönülür.
4. Geçişler sıralı ve doğrulamalı; WDTF "başarısız" derse işlem geri alınır.
5. WDTF sürümü ile Windows derlemesi karşılaştırılır.
6. Secure Boot, HVCI ve bekleyen yeniden başlatma kontrolü.
7. WDTF, makine ayarlarını değiştirmeden (`WDTF_SKIP_MACHINE_CONFIG=1`) ve loglanarak kurulur.
8. Kurulumdan önce sistem geri yükleme noktası.
9. "WDTF'yi kaldır" ve "Kurtarma rehberi" düğmeleri.

## Kurulum paketi (tek tıkla kurulum)
1. WDK'yı bir kez bir bilgisayara kurun (veya `wdksetup.exe /layout <klasör>` ile indirin).
2. `powershell -ExecutionPolicy Bypass -File paket-hazirla.ps1` → `dist\zAlixoBattery-Kurulum.zip`.
   Windows 11 için de: 24H2 WDK ile `-Kaynak` vererek tekrar çalıştırın; `WDTF\26100` eklenir.
3. Diğer bilgisayarda zip'i açın, `zAlixoBattery.exe` → "Tek tıkla kur".
   Geri yükleme noktası → WDTF kurulumu (MSI + .cab) → Program Files'a kopyalama → Başlat menüsü/masaüstü kısayolu → yeniden başlatma.
4. Güncelleme: eski kopyayı bildirim alanından "Çıkış" ile kapatın, yeni zip'teki `zAlixoBattery.exe`'yi açın → "Güncelle".
   Program Files'taki exe değişir, kısayol açıklamaları ve görevler yenilenir; WDTF yeniden kurulmaz.
5. Kaldırma: Ayarlar → Uygulamalar → zAlixoBattery → Kaldır (sanal pil, görevler, WDTF ve program silinir).

## Masaüstü kullanımı
- Kasa tipi okunur; masaüstünde "gerçek pili gizle" yoktur, `DisableRealBatteries` çağrılmaz.
- "Windows açılınca otomatik aç": oturum açılınca (20 sn gecikmeyle) `zAlixoBattery.exe /tray` UAC sormadan başlar ve sanal pili kayıtlı ayarlarla açar (Görev Zamanlayıcı → zAlixoBattery\Otomatik). Açılış sırasında sanal pil hiç açık değildir. Görevler Task Scheduler API'siyle, pil kısıtları kapalı kurulur (schtasks varsayılanı "Pilde" modunda programı durdurabiliyordu).
- Pencere kapatılınca program bildirim alanında çalışmaya devam edebilir; Windows kapanırken sanal pil güvenle kaldırılır.
- Ayarlar (yüzde, AC/DC): `C:\ProgramData\zAlixoBattery\ayarlar.ini`. Kapalıyken de ayarlanabilir.
- Tek kopya çalışır; ikinci kez açılırsa mevcut pencere öne gelir.

## Tasarım (Codex gpt-6.3-astra incelemesi)
Yüksek kontrastlı koyu tema, Türkçe yüzde yazımı (%64), sade pil görseli, uyarı durumunda renklenen durum etiketleri,
numaralı kurulum adımları, yalnızca klavyede görünen odak çerçevesi, Windows "animasyonları azalt" ayarına uyum.

Önizleme: `csc /define:PREVIEW ...` ile derleyip `/demo` argümanıyla açılır (gerçek exe'de yoktur).

Exe'yi taşırsanız sanal pil açıkken taşımayın; açılış görevi exe'nin yolunu kullanır.
