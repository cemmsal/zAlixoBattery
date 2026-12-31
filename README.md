# zAlixoBattery

Windows'ta sanal pil. Pilsiz bir masaüstü bilgisayarda bile görev çubuğunda dizüstü bilgisayar gibi pil simgesi gösterir; yüzdesini ve prizde/pilde durumunu siz ayarlarsınız.

![zAlixoBattery penceresi (önizleme)](docs/ekran.png)

## Özellikler

- Sanal pili tek düğmeyle açma ve kapatma
- Şarj seviyesini %1–%100 arasında ayarlama
- Prizde (AC) / Pilde (DC) geçişi
- Dizüstünde gerçek pili geçici olarak gizleme
- Windows açılınca otomatik başlama, bildirim alanında çalışma
- Koyu tema, klavyeyle kullanım, Türkçe arayüz

Pil simgesi, Microsoft'un sürücü test aracı WDTF'nin (Windows Driver Testing Framework) "SimulatedBatterySystem" özelliğiyle oluşturulur. Programın kendi sürücüsü yoktur.

## Kurmadan önce okuyun

> [!WARNING]
> WDTF, Microsoft'un sürücü **test** aracıdır ve günlük kullanım için tasarlanmamıştır. Bazı bilgisayarlarda kurulumdan sonra Windows'un açılmamasına yol açabilir. Önemli dosyalarınızı yedekleyin ve mümkünse önce sanal makinede deneyin.

- **Windows 10 (2004–22H2, 64 bit)** hedeflenmiştir. Windows 11 denenmedi.
- **Secure Boot veya Bellek bütünlüğü (HVCI) açıkken** risk daha yüksektir; program bu durumda uyarır.
- Yönetici izni gerekir.
- Windows açılmazsa: kurtarma ekranında **Sorun Gider → Gelişmiş Seçenekler → Sistem Geri Yükleme** ile kurulumdan önceki noktaya dönün. Aynı bilgi programdaki "Kurtarma rehberi"nde de var.

### Riski azaltmak için yapılanlar

1. Kurulumdan önce sistem geri yükleme noktası oluşturulur.
2. WDTF sade kurulur: sanal pil için gerekmeyen `IoSpy`, `MSDMFilt` ve `button` test sürücüleri atlanır.
3. WDTF sürümünün Windows sürümüne uyup uymadığına bakılır.
4. Windows kapanırken ve program kapanırken sanal pil kaldırılır.
5. Bilgisayar aniden kapanırsa, sonraki açılışta çalışan bir güvenlik görevi sanal pili kapatır.
6. Her adım doğrulanır; hata olursa geri alınır.

## Kurulum

Microsoft'un WDTF dosyaları bu depoda **yoktur**; onları Microsoft'un WDK'sından (Windows Driver Kit) almanız gerekir.

1. Depoyu indirin ve `build.cmd` dosyasını çalıştırın. Ek bir şey kurmanız gerekmez, Windows ile gelen .NET Framework derleyicisi kullanılır. Sonuç: `bin\zAlixoBattery.exe`
2. Windows 10 için WDK 10.0.19041'i [Microsoft'un sayfasından](https://learn.microsoft.com/windows-hardware/drivers/download-the-wdk) edinin. Kurmadan yalnızca dosyaları indirmek için: `wdksetup.exe /layout C:\wdk`
3. Kurulum paketini hazırlayın:
   ```
   powershell -ExecutionPolicy Bypass -File paket-hazirla.ps1 -Kaynak C:\wdk
   ```
   Sonuç: `dist\zAlixoBattery-Kurulum.zip`
4. Zip'i açın, `zAlixoBattery.exe`'yi çalıştırın, **Tek tıkla kur**'a basın ve bilgisayarı yeniden başlatın.

## Güncelleme

1. Programdaki **Güncellemeleri denetle** düğmesi yeni sürüm olup olmadığını söyler ve isterseniz indirme sayfasını açar.
2. Çalışan programı bildirim alanındaki simgeden **Çıkış** ile kapatın.
3. Yeni `zAlixoBattery.exe`'yi açıp **Güncelle**'ye basın. Ayarlar korunur, WDTF yeniden kurulmaz.

## Kaldırma

Ayarlar → Uygulamalar → zAlixoBattery → Kaldır. Sanal pil, zamanlanmış görevler, WDTF ve program kaldırılır. Ardından bilgisayarı yeniden başlatın.

## Gizlilik

- İnternete yalnızca **Güncellemeleri denetle**'ye bastığınızda bağlanır ve GitHub'dan son sürüm numarasını okur.
- Kendiliğinden hiçbir şey indirmez veya kurmaz; kullanım verisi toplamaz.
- Ayarlar ve loglar yalnızca bilgisayarınızda, `C:\ProgramData\zAlixoBattery` klasöründe durur.

## Geliştiriciler için

| Dosya | İçerik |
|---|---|
| `src/Program.cs` | Kaynağın tamamı (C# 5, WinForms) |
| `build.cmd` | Derleme |
| `paket-hazirla.ps1` | WDTF ile birlikte kurulum paketi |
| `ikon-olustur.ps1` | `src/zalixo.ico` dosyasını üretir |

| Komut satırı | Görevi |
|---|---|
| `/tray` | Bildirim alanında başlar, sanal pili kayıtlı ayarlarla açar |
| `/restore` | Sanal pili kapatır (açılıştaki güvenlik görevi kullanır) |
| `/uninstall` | Her şeyi kaldırır |

Zamanlanmış görevler: `zAlixoBattery\Otomatik` (oturum açılışı) ve `zAlixoBattery\GeriDonus` (açılış, SYSTEM).

Arayüzü sanal pil kurmadan görmek için `csc /define:PREVIEW` ile derleyip `/demo` ile açın.

## Lisans

[MIT](LICENSE). WDTF ve WDK Microsoft'a aittir ve kendi lisans koşullarına tabidir.
