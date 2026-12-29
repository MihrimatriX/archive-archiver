# Arşivci

**Türkçe** · [English](README.en.md)

**Dağınık film ve dizi dosyalarını afişli, düzenli bir arşive çeviren Windows uygulaması.**

`Deadpool.2016.1080p.BluRay.x264-SPARKS.mkv` gibi dosyaları tanır, bilgilerini TMDb, OMDb ve Fanart.tv'den bulur, `Deadpool (2016)` klasörüne taşır, klasöre filmin görselinden bir ikon yapar, tür, oyuncular, puanlar, ses/altyazı dilleri gibi bilgileri Netflix tarzı tek sayfalık bir `Bilgi.html`'ye yazar ve DVD ile Blu-ray kutusunun şeffaf kılıfına girecek basılabilir kapaklar (`kapak-dvd.jpg`, `kapak-bluray.jpg`) hazırlar.

**[⬇ Son sürümü indir](https://github.com/MihrimatriX/archive-archiver/releases/latest)**: kurulum yok, tek `.exe`, .NET kurmana gerek yok. · **[Tanıtım sayfası](https://mihrimatrix.github.io/archive-archiver/)**

![Arşivci: eşleştirmeden sonra her dosya, oluşturulacak klasör ikonuyla görünür](docs/screenshot.png)

## Önce / sonra

```
E:\İndirilenler\
├── Deadpool.2016.1080p.BluRay.x264-SPARKS.mkv
├── Deadpool.2016.1080p.BluRay.x264-SPARKS.tr.srt
├── Breaking.Bad.S01E01.720p.HDTV.mkv
└── Breaking.Bad.S01E02.720p.HDTV.mkv
```

```
E:\Arşiv\
├── _arsivci_kayit.txt
├── Kütüphane.html
├── Deadpool (2016)\
│   ├── Deadpool.2016.1080p.BluRay.x264-SPARKS.mkv
│   ├── Deadpool.2016.1080p.BluRay.x264-SPARKS.tr.srt
│   ├── Bilgi.html
│   ├── kapak-dvd.jpg
│   └── kapak-bluray.jpg
└── Breaking Bad (2008)\
    ├── Bilgi.html
    ├── kapak-dvd.jpg
    ├── kapak-bluray.jpg
    └── Season 01\
        ├── Breaking.Bad.S01E01.720p.HDTV.mkv
        ├── Breaking.Bad.S01E02.720p.HDTV.mkv
        ├── Bilgi.html
        ├── kapak-dvd.jpg
        └── kapak-bluray.jpg
```

Her klasörde ayrıca gizli `folder.ico`, `folder.jpg`, `fanart.jpg`, `logo.png`, `disc.png`, `desktop.ini` ve `.arsivci.json` dosyaları bulunur. Bunlar Gezgin'de klasörün afişli ikonla görünmesini ve üzerine gelince konu özetinin çıkmasını sağlar.

## Özellikler

- **Dosya adını anlar.** `1080p`, `BluRay`, `x265`, `WEB-DL`, `TR Dublaj` gibi etiketleri atar; yılı ve bölüm bilgisini çıkarır: `S01E02`, `1x02`, `1. Sezon 3. Bölüm`, `S01B03`, `Season 1 Ep 3`, `2nd Season - 05`, `[SubsPlease] Frieren - 05`; bir dosyadaki iki bölümü de (`S01E01-E02`). Yıl başta (`(2010) Inception`, `2010 - Inception`) ya da köşeli parantezde (`Fight Club [1999]`) de olabilir; baştaki sıra numarasını (`01. Iron Man`) ve sondaki `CD1`'i atar. Yıl sandığı sayıyla eşleşme bulamazsa onu başlığın parçası olarak da dener (`Wonder Woman 1984`), iki dilde yazılmış adlarda (`Fight Club - Dövüş Kulübü (1999)`) adları ayrı ayrı arar. Dosyanın adı sadece `S01E01.mkv` ya da `3. Bölüm.mp4` ise dizi adını ve sezonu üst klasörden (`Breaking Bad\Season 1\`, `Gibi 2. Sezon\`) alır; sezon klasöründe `03.mkv` ya da `Bölüm 3.mp4` bile yeter. `Disc 1`, `1080p`, `Bölümler`, `Specials` gibi yapımın adını söylemeyen klasörleri atlayıp bir üsttekine bakar. `film.mkv` gibi bir şey söylemeyen adlarda filmin adını klasörden okur.
- **Yanlış okursa düzeltirsin.** Sağ paneldeki **Film mi, dizi mi?** bölümünde dosyanın film mi dizi mi olduğunu, sezonunu ve bölümünü değiştirebilirsin. Adında sezon yazmayan bölümlerin (`Kurtlar Vadisi 97. Bölüm`, `Dark.203`) sezonu TMDb'deki bölüm sayılarından hesaplanır ve dosya **Kontrol et** ile işaretlenir; sayılar bilinmiyorsa 1. sezon varsayılır. Birini düzeltirsen dizinin aynı sezona konan, sezonu yazmayan öteki bölümleri de düzelir. Film mi bölüm mü belli olmayan adlar (`Band.of.Brothers.Part.01`, `Leyla ile Mecnun 103`, `The.Daily.Show.2024.03.12`) önce film olarak aranır; tam uyan çıkmazsa dizi olarak denenir.
- **Doğru eşleşmeyi seçer.** Başlık benzerliğine, yıla ve popülerliğe bakar: `12 Monkeys` dosyası 2026 yapımı bir kısa filmle değil, 1995 filmiyle eşleşir. Yanlış eşleşen bir dosyayı sağ panelden arayıp düzeltebilirsin; arama kutusuna yapımın TMDb ya da IMDb bağlantısını yapıştırırsan doğrudan onunla eşleşir. Düzeltme dizinin tüm bölümlerine uygulanır. Aynı adlı iki diziyi dosya adındaki yıldan ayırır.
- **Düzeltmeni unutmaz.** Kütüphaneyi yeniden taradığında, Arşivci'nin düzenlediği bir klasördeki dosyanın ne olduğunu klasörün kendi kaydından okur; elle düzelttiğin bir film eski yanlış yerine dönmez. Düzeltilen film taşınınca Arşivci'nin yaptığı eski klasör de temizlenir: afiş, ikon ve sayfaları silinir, içinde başka bir şey yoksa klasör kalkar. Kendi açtığın klasörlere dokunmaz.
- **Adım adım yönlendirir.** Üstteki *1 Tara › 2 Eşleştir › 3 Uygula* çubuğu nerede olduğunu gösterir; mavi düğme hep sıradaki adımı yapar. Klasörü pencereye sürükleyip bırakmak da kaynak olarak seçip tarar.
- **Filtreler.** Listenin üstündeki çipler *Kontrol et*, *Kopya*, *Bulunamadı*, *Hata*, *Dahil değil* ve *Taşındı* dosyaları sayılarıyla ayırır; arama kutusu ada göre süzer. *Hepsini dahil et* görünen dosyaları tek seferde işaretler.
- **Emin olmadığını söyler.** Yıl tutmuyorsa (`Dune 1984` → 2021 yapımı), başlık tam uymuyorsa ya da aynı adda bilinen birden çok yapım varsa (`Dune.mkv`: 1984 mü, 2021 mi?) dosya sarı **Kontrol et** ile işaretlenir; yalnızca bunlara bir göz atman yeter. Sarı eşleşme doğruysa sağ paneldeki listeden onu seç, işareti kalkar. *Uygula* onayı, kalan sarı dosyaların sayısını da söyler.
- **Önce önizleme.** *Uygula*'ya basana kadar hiçbir dosya taşınmaz.
  - **Izgara** görünümünde her dosya, oluşturulacak klasör ikonuyla görünür.
  - **Liste** görünümünde her dosyanın tam hedef yolu görünür.
- **Günlük.** Alttaki panel her adımı ve dosya başına sonucu (neyle eşleşti, nereye taşındı, hangi hata çıktı) renkli olarak listeler. Durum çubuğundaki *Günlük* düğmesiyle gizlenip açılır.
- **Dosyalarına zarar vermez.**
  - Hiçbir dosyanın üzerine yazmaz.
  - Her taşıma `_arsivci_kayit.txt` dosyasına kaydedilir; kayıt yazılamıyorsa dosya taşınmaz.
  - Farklı sürücüye taşırken önce `.arsivci-part` uzantılı bir kopya yazar, boyutunu (istersen SHA-256 özetini) kaynakla karşılaştırır, ancak ondan sonra kaynağı siler. İşlem yarıda kalırsa ya da *Durdur*'a basarsan yarım kopya silinir, kaynak yerinde durur.
  - Büyük taşımalarda durum çubuğu ilerlemeyi, hızı ve kalan süreyi gösterir.
  - Hedef sürücüde yer yetmeyecekse ya da sürücü FAT32 olduğu için 4 GB'tan büyük dosyaları almayacaksa *Uygula* onayında söyler.
  - Taşıma sürerken pencereyi kapatırsan önce sorar; durdurursan yarım kopyayı temizleyip öyle kapanır.
- **Kopyaları yakalar.** Aynı film (ya da dizide aynı bölüm) kütüphanede zaten varsa veya bu taramada birden fazla dosya varsa kart **Kopya** ile işaretlenir; sağ panel iki dosyanın çözünürlük, HDR, ses ve boyut bilgisini yan yana gösterir. İstemediğinin işaretini kaldırman yeter. Bir filmin `CD1` ve `CD2` parçaları kopya sayılmaz.
- **Dosya adlarına dokunmaz.** Uygulama yalnızca klasörü belirler. Videoyla aynı adı taşıyan altyazılar (`.srt`, `.ass`, `.sub/.idx`, `.vtt`…) videoyla birlikte taşınır; yanındaki `Subs` ya da `Altyazı` klasöründekiler de, hangi videoya ait oldukları belliyse.
- **Okunur klasör adları.** Orijinal ad Latin alfabesindeyse klasör onu kullanır (`Le Fabuleux Destin d'Amélie Poulain`). Değilse İngilizce adı kullanır, böylece Korece ya da Hintçe bir başlık da okunabilir kalır.
- **3D görünümlü, afişli klasör ikonu.** Klasörün ön kapağı izleyiciye doğru açılmış durur: içinden kâğıtlar görünür, üstten ışık alır, kalınlığı ve yere düşen gölgesi vardır. Ön kapakta filmin geniş görseli var. Logo sağa yaslı durur ve klasörün üst kenarından dışarı taşar; logo yoksa filmin adı yazılır. Dizi sezonlarında bir de `S01` rozeti bulunur. Resmi beğenmezsen dosyayı seç, sağ paneldeki **Klasör ikonu** oklarıyla başka bir görsel seç; *Uygula* onu kullanır.
- **Bilgi.html**, tarayıcıda açılan Netflix tarzı tek sayfadır:
  - üstte filmin arka plan görseli, logosu, yılı, süresi, türü, `1080p` / `HDR10` / `5.1` rozetleri, sloganı ve konusu
  - afiş, IMDb / Rotten Tomatoes / Metacritic / TMDb puan kartları, yönetmen, oyuncular, orijinal ad, ödüller, IMDb ve TMDb bağlantıları
  - her video için çözünürlük, codec, HDR, ses dilleri ve kanalları, gömülü ve harici altyazılar (MediaInfo ile)
  - dönen disk görseli ve DVD ile Blu-ray kapaklarının önizlemesi

  Resimleri klasördeki dosyalardan aldığı için internetsiz de, diske yazılmış hâliyle de çalışır.
- **DVD ve Blu-ray kapağı.** Kutunun şeffaf kılıfına giren kâğıt, 300 dpi; gerçek boyutta yazdırıp kesmen yeterli:
  - `kapak-dvd.jpg`: DVD kutusu, 273 × 183 mm, siyah "DVD VIDEO" şeridiyle
  - `kapak-bluray.jpg`: Blu-ray kutusu, 269 × 148 mm, mavi "BLU-RAY DISC" şeridiyle

  Format şeridi ön yüzün üstünde durur, format adı sırtın tepesinde de yazar (resmi logolar değil, düz yazı). Ön yüzde yüksek çözünürlüklü afiş, sırtta logo ve yıl (dizide sezon), arkada arka plan görseli, slogan, konu, üç sahne, künye, teknik rozetler ve puanlar bulunur. Hazır taranmış kapak sunan ücretsiz bir servis olmadığı için kapak TMDb, OMDb ve Fanart.tv'den gelen görsel ve bilgilerle çizilir.
- **Kütüphane sayfası.** Kütüphanenin köküne `Kütüphane.html` yazar: bütün film ve diziler afişleriyle, puan ve rozetleriyle; ada, oyuncuya ve yönetmene göre arama, tür ve koleksiyon filtresi, son eklenen / ad / yıl / puan / boyut sıralaması ve "izlendi" işareti (tarayıcıda saklanır). İnternetsiz, NAS'tan ya da diskten açılır. *Kütüphane* menüsündeki **Kütüphane sayfasını aç** ile de açılır.
- **Koleksiyon klasörleri (isteğe bağlı).** Açıksa bir TMDb koleksiyonuna ait filmler ortak, afiş ikonlu bir klasöre girer: `Yüzüklerin Efendisi Serisi\The Lord of the Rings - The Fellowship of the Ring (2001)\`.
- **Eksik altyazı (isteğe bağlı).** Açıksa Uygula, seçtiğin dilde (ör. `tr, en`) altyazısı olmayan videolar için OpenSubtitles'tan bir altyazı indirir ve `Film.tr.srt` olarak videonun yanına koyar. Önce dosya özeti tutan, yani tam o sürüme göre zamanlanmış altyazıyı seçer; makine çevirilerini almaz. İki bölümlük dosyalara (`S01E01-E02`) yalnızca tam o dosyaya ait altyazıyı indirir, tek bölümünki yarısında biterdi. Gömülü altyazılar da sayılır, etiketsiz bir `Film.srt` varsa dokunmaz. Uzun sürerse **Durdur** yalnızca altyazı aramasını bitirir, klasörler yine tamamlanır. İndirilenler *Geri al* ile silinir.
- **Disk hazırla.** Bir klasörü CD/DVD/Blu-ray'e hazırlar (ayrıntılar aşağıda).

## Kullanım

1. **İndir ve çalıştır.** Exe imzasız olduğu için Windows "bilgisayarınızı korudu" uyarısı verebilir: **Ek bilgi → Yine de çalıştır**.
2. **Ayarlar**'dan API anahtarlarını gir (aşağıdaki tabloya bak). Her anahtarın yanındaki **Test et**, o anahtarla örnek bir film çeker ve çalışıp çalışmadığını hemen altına yazar; *Kaydet*'e basmadan da dener.
3. **Kaynak** olarak dağınık dosyaların olduğu klasörü, **Kütüphane** olarak düzenli arşivin gideceği klasörü seç. Kütüphane boş bırakılırsa kaynak klasörün içi düzenlenir.
4. **1 Tara** (F5): videoları bulur (`.mkv`, `.mp4`, `.avi`, `.ts`, `.rmvb`, `.vob`, `.iso` ve benzerleri). Klasörü pencereye sürüklemek de aynı işi yapar. Gizli/sistem dosyaları ve 300 MB'tan küçük `sample` dosyaları atlanır. Klasör hâlinde kopyalanmış Blu-ray ve DVD'ler (`BDMV`, `VIDEO_TS`) olduğu gibi bırakılır; dosyaları ayrılırsa oynamazlar. İçinde DVD ya da Blu-ray olmayan `.iso` dosyaları (kurulum diski, oyun) atlanır.
5. **2 Eşleştir** (F6): bilgileri getirir ve kartlarda klasör ikonlarını gösterir.
   - Yanlış eşleşen bir dosyayı seçip sağ panelden düzelt.
   - Taşınmasını istemediklerinin işaretini kaldır (seçiliyken Boşluk tuşu da olur).
   - Sarı **Kontrol et** ve **Kopya** çipleriyle yalnızca bakman gerekenleri listele.
   - Hedef yollarını görmek için sağ üstten **Liste** görünümüne geçebilirsin.
6. **3 Uygula** (Ctrl+Enter): onay verdiğinde dosyaları taşır, afişleri indirir; ikonları, `Bilgi.html` sayfalarını, DVD/Blu-ray kapaklarını ve `Kütüphane.html`'i oluşturur. Taşıma sürerken **Durdur** (Esc) sıradaki dosyaya geçmeden durur.
7. **Kütüphane › Son Uygula'yı geri al**: kütüphanedeki son Uygula'yı geri alır; dosyalar eski yerine döner, indirilen altyazılar ve boşalan klasörler silinir. Eski yerinde aynı adlı dosya varsa o dosyaya dokunulmaz. Bir dosya geri taşınamazsa (oynatıcıda açık, eski sürücü takılı değil) ötekiler yine döner; *Geri al* bir sonraki seferde yalnızca kalanları dener. Uzun sürerse **Durdur**'a basabilirsin, kalanlar sonra geri alınır. Harici diskin harfi değiştiyse dosyaları yeni harfinde bulur; hiçbir dosya geri dönemezse geri alma hakkın durur.

Kısayollar: F5 tara · F6 eşleştir · Ctrl+Enter sıradaki adım · Ctrl+F filtrele · Boşluk dahil et/çıkar · Ctrl+L günlük · Ctrl+, ayarlar · Esc durdur/kapat.

**Kütüphane › İkonları ve sayfaları yenile**, kütüphanede daha önce düzenlenmiş klasörlerin afişlerini, ikonlarını, `Bilgi.html` sayfalarını ve DVD/Blu-ray kapaklarını yeniden oluşturur. Eski sürümlerin yazdığı `Bilgi.txt` ve `kapak.jpg` bu sırada yenileriyle değiştirilir.

## API anahtarları

Anahtarların hepsi ücretsiz. En az **TMDb** ya da **OMDb** gerekli; en iyi sonucu üçü birlikte verir.

| Servis | Ne getirir | Anahtar |
|---|---|---|
| [TMDb](https://www.themoviedb.org/settings/api) | Arama, Türkçe ad ve konu, afiş, arka plan, logo, oyuncular | v3 API anahtarı ya da v4 okuma token'ı, ikisi de çalışır |
| [OMDb](https://www.omdbapi.com/apikey.aspx) | IMDb, Rotten Tomatoes, Metacritic puanları, ödüller | Anahtar e-postayla gelir; e-postadaki etkinleştirme linkine tıklamadan çalışmaz |
| [Fanart.tv](https://fanart.tv/get-an-api-key/) | HD logo, yüksek çözünürlüklü afiş, sezon afişleri, disk görseli | İsteğe bağlı |
| [OpenSubtitles.com](https://www.opensubtitles.com/consumers) | Eksik altyazılar | İsteğe bağlı; yalnızca *Eksik altyazıyı indir* açıksa. Anahtarsız hesapların günlük indirme hakkı sınırlıdır, dolunca Arşivci kalan videolar için aramayı bırakır |

**Bilgi dili** *Türkçe* seçiliyken Türkçe konu özeti olmayan yapımlarda İngilizce özet kullanılır. Dili eşleştirmeden sonra değiştirirsen listedeki yapımların bilgileri yeni dilde yeniden alınır; kütüphanedeki klasörler için *İkonları ve sayfaları yenile* de. Ayarlar `%APPDATA%\ArchiveArchiver\settings.json` dosyasında saklanır; API anahtarları bu Windows kullanıcısına özel olarak şifrelenir (DPAPI). Eski sürümlerin düz metin anahtarları okunur ve ilk kayıtta şifrelenir. Dosyayı başka bir bilgisayara taşırsan anahtarları yeniden girmen gerekir.

Ayar dosyası bozulursa (ör. elektrik kesintisi) Arşivci bir önceki kaydı (`settings.yedek.json`) kullanır ve bunu söyler.

**Yeni sürüm bildirimi:** Arşivci açılışta, günde en çok bir kez GitHub'a son sürüm numarasını sorar ve yenisi varsa durum çubuğunda gösterir. Kendiliğinden hiçbir şey indirmez, dosyaların hakkında bilgi göndermez. **Ayarlar › Hakkında**'dan kapatabilirsin.

## Disk hazırlama

**Disk hazırla** ile bir klasör seçtiğinde Arşivci şunları yapar:

- `autorun.inf` ve disk ikonunu ekler.
- Klasörde tek video varsa disk takılınca o video oynatılır. Birden fazla varsa afişlerden oluşan bir menü (`menu.hta`) açılır: her film klasörü ve klasörde doğrudan duran her video (bir sezonun bölümleri gibi) için bir kart.
- Toplam boyuta göre hangi diske sığdığını söyler: CD, DVD, DVD DL, BD-25 ya da BD-50.

Diske klasörün **kendisini değil, içindekileri** kök dizine yaz.

## Notlar

- **Klasörler "salt okunur" görünüyor.** Windows özel klasör ikonunu ancak bu işaretle gösterir. İçindeki dosyalar etkilenmez.
- **Kayıt dosyası:** `_arsivci_kayit.txt` her satırda `tarih ⇥ nereden ⇥ nereye` tutar; indirilen altyazılar `#made ⇥ yol` satırıyla yazılır. *Geri al* da buradan okur, ama kayıtta ne yazarsa yazsın yalnızca bu kütüphanenin içindeki video ve altyazılara dokunur.
- **`.arsivci.json`:** her film/dizi klasöründeki gizli dosya; TMDb kimliğini, bilgileri ve rozetleri tutar. *Eşleştir* düzenlenmiş dosyaların ne olduğunu, *İkonları yenile* ve `Kütüphane.html` de bilgileri bundan okur. Eski sürümlerin klasörleri ilk yenilemede bu dosyayı alır.
- **Aynı anda tek pencere açılır.** İki pencere aynı ayarları paylaşıp aynı dosyaları taşımaya çalışabilirdi.
- **Beklenmeyen hatalar** `%APPDATA%\ArchiveArchiver\hata.txt` dosyasına yazılır. Dosya bilgisayarında kalır; hata bildirirken eklersen önce içindeki klasör ve dosya adlarına bak.
- **Exe'yi doğrulama:** v1.5.0'dan itibaren her exe'nin bu depoda derlendiğini gösteren imzalı bir kaydı var: `gh attestation verify Arsivci-1.5.0-win-x64.exe --repo MihrimatriX/archive-archiver`. Güvenlik açığı bildirmek için: [SECURITY.md](SECURITY.md).

## Kaynaktan derleme

[.NET 10 SDK](https://dotnet.microsoft.com/download) gerekir.

```powershell
dotnet publish -c Release -o publish
```

Komut `publish\ArchiveArchiver.exe` dosyasını üretir. Sürüm numarası vermediğin için kendini "geliştirme derlemesi" sayar ve yeni sürüm aramaz; denemek için `-p:Version=1.4.0` ekle. Bu tek dosyanın içinde .NET, WPF ve MediaInfo vardır. Paketlerden birinde bilinen yüksek ya da kritik bir güvenlik açığı varsa derleme durur (NuGet denetimi, `NU1903` / `NU1904`).

### Kendi kendini test

```powershell
# ad ayrıştırma ve eşleştirme testleri (çıkış kodu 0 = geçti)
(Start-Process .\publish\ArchiveArchiver.exe '--selftest' -Wait -PassThru).ExitCode

# + taşıma, ikon, Bilgi.html, Kütüphane.html, DVD/Blu-ray kapağı, disk ve geri alma testleri; geçici bir klasörde çalışır, internet kullanmaz
(Start-Process .\publish\ArchiveArchiver.exe '--selftest','C:\yol\ornek.mp4' -Wait -PassThru).ExitCode

# pencerenin birkaç hâlinin ekran görüntüsü (uydurma afişlerle, internetsiz)
(Start-Process .\publish\ArchiveArchiver.exe '--screenshot','C:\yol\ekranlar' -Wait -PassThru).ExitCode
```

İlk komut, sürücüler arası taşımayı (kopya, ilerleme, durdurma, doğrulama), API anahtarı şifrelemesini ve ana pencerenin XAML'ının açıldığını da dener.

### Deneme modu

```powershell
.\publish\ArchiveArchiver.exe --deneme
```

Pencerenin tamamını gerçek dosyalarına dokunmadan denemek için. `%TEMP%\arsivci-deneme` altına sahte bir indirilenler klasörü ve boş bir arşiv kurar (her açılışta sıfırdan) ve ayrı bir `settings.json` kullanır; API anahtarların gerçek ayarlardan yalnızca okunur. Tara, Eşleştir, Uygula ve Geri al'ı burada güvenle deneyebilirsin.

### Sürüm çıkarma

`main`'e her push yeni bir sürüm çıkarır; yalnızca exe'ye girmeyen dosyalar (tanıtım sayfası, README'ler, hata formu) değiştiyse çıkarmaz. [Release workflow'u](.github/workflows/release.yml) exe'yi derler, self-test'leri (2 saniyelik bir test videosuyla dosya testleri dahil) çalıştırır; hepsi geçerse son `v*` etiketinin bir sonraki yamasını (`v1.3.0` → `v1.3.1`) etiketler, release'i oluşturur ve `Arsivci-1.3.1-win-x64.exe` dosyasını ekler. Sürüm notu commit mesajlarından oluşur. Testlerden biri kalırsa sürüm çıkmaz.

Commit mesajında (squash merge'de PR başlığında):

| Yazarsan | Sonuç |
|---|---|
| hiçbir şey | yama: `v1.3.0` → `v1.3.1` |
| `#minor` | `v1.3.0` → `v1.4.0` |
| `#major` | `v1.3.0` → `v2.0.0` |
| `[skip release]` | derlenir ve test edilir, sürüm çıkmaz |

Belirli bir sürüm numarası istersen etiketi elle gönder:

```powershell
git tag v1.5.0
git push origin v1.5.0
```

Pull request'lerde ve elle başlatılan çalışmalarda aynı derleme ve testler çalışır, sürüm çıkmaz; exe ve pencerenin ekran görüntüleri Actions sayfasında artifact olarak durur.

[Dependabot](.github/dependabot.yml) her hafta paket ve action güncellemeleri için pull request açar; NuGet güncellemesini birleştirmek yeni sürüm çıkarır, action güncellemesi çıkarmaz. [CodeQL](.github/workflows/codeql.yml) kodu her push'ta ve haftada bir güvenlik açıklarına karşı tarar.

## Kullanılanlar

[WPF-UI](https://github.com/lepoco/wpfui) · [MediaInfo](https://mediaarea.net/MediaInfo) · [TMDb](https://www.themoviedb.org) · [OMDb](https://www.omdbapi.com) · [Fanart.tv](https://fanart.tv) · [OpenSubtitles](https://www.opensubtitles.com)

## Lisans

[MIT](LICENSE). Exe'nin içindeki kütüphanelerin lisansları: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

<sub>This product uses the TMDB API but is not endorsed or certified by TMDB.</sub>
