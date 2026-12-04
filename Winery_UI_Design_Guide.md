# Winery Incremental — UI Design & Unity Implementation Guide

## 1. Amaç

Mevcut 3D co-op incremental şarap üretimi oyununa sade, okunaklı ve tutarlı bir UI uygula. Oyun üzüm toplama, taşıma, ezme, fermantasyon ve büyük şarap şişesini doldurma üzerine kurulu. Arayüz bu döngüyü desteklemeli, oyun dünyasının önüne geçmemeli.

**Görsel hedef:** sıcak, kırsal bir şarap köyü; ahşap, krem/parşömen, şarap bordosu ve zeytin yeşili. Casual farm estetiği olsun ancak mobil oyun gibi kalabalık, aşırı parlak veya dekoratif olmasın. PC/FPS oynanışına uygun kompakt bir HUD kullan.

Bu belgeyi uygulama talimatı olarak kullan. Önce mevcut Unity projesini, sahneleri, Canvas'ları, UI scriptlerini, input sistemini, upgrade ve inventory sistemlerini incele. Mevcut gameplay mantığını ve multiplayer mimarisini değiştirmeden arayüzü iyileştir. Bu dokümandaki ekranlar örnektir; projede karşılığı olmayan mekanikleri sırf UI için ekleme.

## 2. Renk paleti

| Renk | HEX | Kullanım |
|---|---|---|
| Wine Burgundy | `#783C49` | Ana aksiyon, satın alma/upgrade butonu, şarap göstergesi |
| Deep Burgundy | `#592632` | Bordo buton pressed/selected durumu |
| Olive Green | `#7B8650` | Başarı, üretim ilerlemesi, start/collect aksiyonu |
| Dark Olive | `#526138` | Yeşil buton pressed durumu |
| Parchment | `#EAE0CC` | Ana panel zeminleri |
| Light Cream | `#FCF5E7` | İç kartlar, açık zemin ve açık buton yazıları |
| Warm Beige | `#CDBBA1` | İkincil yüzeyler, boş progress bar |
| Dark Wood | `#493526` | Ana metin, başlıklar ve koyu çerçeveler |
| Muted Brown | `#776751` | İkincil açıklamalar |
| Gold | `#D4B16A` | Para, fiyat, küçük vurgu |
| Disabled Gray | `#96908A` | Devre dışı butonlar |

Renkler hedef palettir; sprite'lar zaten kendi renk ve gölgelendirmelerine sahip. Unity Image üzerinde varsayılan tint beyaz (`#FFFFFF`) olsun. Sprite rengini gereksiz yere çarpma; normal, hover ve pressed varyasyonlarında ölçülü tint kullan. Dolu/boş durumları yalnızca renk ile değil, metin veya ikonla da anlat.

## 3. Kullanılacak görseller

Ana UI kaynağı: `şarap_bağı_oyun_arayüzü_sprite_sayfası.png` (1448 × 1086, RGBA).

Bu dosya minimal sprite sheet'tir. Önceki, çok daha kalabalık UI sheet'lerini ana arayüz kaynağı olarak kullanma. Ayrı üretilen fishing rod görseli (`a_clean_high_detail_game_style_png_illustration.png`, 1774 × 887) varsa bunu yalnızca olta ikonu olarak kullan; başka bir panelin parçası değildir.

Görseller projede farklı bir isimle bulunuyorsa mevcut dosyayı tespit et; yoksa import edilmesini sağla. Tüm sheet'i tek bir UI paneli olarak ekleme. Her bağımsız öğeyi sprite olarak ayır ve yeniden kullanılabilir prefab'lar oluştur.

Önerilen klasörler:

```text
Assets/UI/
  Art/
    Source/
    Sprites/
  Fonts/
  Prefabs/
    Components/
    HUD/
    Menus/
  Scripts/
```

Projede zaten bir UI klasör standardı varsa ona uy.

## 4. Sprite sheet haritası

Aşağıdaki rect değerleri kaynak PNG'nin sol üst köşesinden ölçülen **yaklaşık piksel sınırlarıdır** (`xMin, yMin, xMax, yMax`). Alpha içeriğine göre çıkarılmıştır; import sırasında görsel olarak kontrol et ve komşu sprite'a taşmadan şeffaf kenarlara birkaç piksel boşluk bırak. Unity SpriteRect alt-sol koordinat kullanıyorsa `y = 1086 - yMax`, `width = xMax - xMin`, `height = yMax - yMin` ile dönüştür.

| Sprite adı | Yaklaşık rect | Image Type / kullanım |
|---|---|---|
| `panel_large_vine` | 40, 9, 942, 395 | Sliced; büyük menü, upgrade penceresi |
| `panel_small_vine` | 975, 39, 1410, 379 | Sliced; küçük makine/upgrade menüsü |
| `row_upgrade_reference` | 50, 424, 955, 608 | Sadece referans veya sabit dekoratif taban; içeriği yeniden oluştur |
| `hud_coin` | 1011, 409, 1391, 502 | Sliced (sol ikon korunmalı) veya sabit oran; para göstergesi |
| `tooltip` | 998, 528, 1261, 653 | Simple; küçük tooltip, ok ucunu esnetme |
| `button_close` | 1299, 531, 1405, 638 | Simple; pencere kapatma |
| `button_green` | 45, 669, 362, 749 | Sliced; start/collect/confirm |
| `button_burgundy` | 393, 670, 710, 750 | Sliced; upgrade/buy/sell |
| `button_cream` | 739, 672, 1054, 750 | Sliced; secondary/back/cancel |
| `button_disabled` | 1084, 672, 1402, 751 | Sliced; disabled state |
| `tabs_reference` | 67, 779, 641, 870 | Sekme tasarım referansı; tek tek dinamik tab oluştur |
| `progress_track` | 721, 777, 1362, 816 | Sliced; boş progress arka planı |
| `progress_example` | 721, 833, 1362, 873 | Sadece referans; kısmen dolu görseli doğrudan kullanma |
| `icon_grapes` | 49, 906, 200, 1069 | Simple, Preserve Aspect |
| `icon_bucket` | 248, 908, 391, 1070 | Simple, Preserve Aspect |
| `icon_wine` | 456, 890, 526, 1074 | Simple, Preserve Aspect |
| `icon_barrel` | 581, 914, 756, 1073 | Simple, Preserve Aspect |
| `icon_coin` | 795, 934, 921, 1063 | Simple, Preserve Aspect |
| `icon_plus` | 967, 948, 1054, 1035 | Simple |
| `icon_settings` | 1083, 942, 1184, 1043 | Simple |
| `icon_star` | 1208, 943, 1301, 1035 | Simple |
| `icon_check` | 1325, 953, 1418, 1031 | Simple |

**Dikkat:** upgrade satırının içinde yeşil buton ve ikon yuvası zaten çizilmiş. Bu görseli olduğu gibi stretch ederek üstüne ikinci bir buton yerleştirme. Bunun yerine sade bir kart arka planı kullanıp ikon yuvasını, yazıları ve ayrı button sprite'ını Unity'de birleştir. Benzer şekilde progress örneğinde dolgu sabit olarak çizilmiş; bunu dinamik ilerleme göstergesi sanma.

## 5. Unity import ve 9-slice kuralları

### Texture Import

- Texture Type: `Sprite (2D and UI)`.
- Sprite Mode: sheet için `Multiple`, ayrı ikonlar için `Single`.
- Mesh Type: `Full Rect`.
- Pixels Per Unit: `100` (proje başka bir standarda sahipse onu kullan).
- Alpha Source: `Input Texture Alpha`; Alpha Is Transparency: açık.
- Filter Mode: `Bilinear`, Wrap Mode: `Clamp`.
- Generate Mip Maps: kapalı (Canvas UI için).
- Max Size: `2048` veya kaynak çözünürlüğü koruyacak bir değer; platform override'larını da kontrol et.
- İlk aşamada Compression: `None`; sonra görsel kaliteyi bozmayan optimizasyon değerlendir.
- Sprite Editor'da manual slicing kullan. Otomatik slicing, birbirine bağlı dekorasyonlar ve gölgeler yüzünden hatalı olabilir.
- Gerekirse bağımsız sprite'ları PNG olarak ayır; şeffaflığı koru. Kaynak görseli silme.

### 9-slice

Unity Sprite Editor içindeki `Border` değerlerini ayarla, ardından Canvas Image bileşeninde `Type = Sliced` ve `Fill Center = true` kullan. Böylece köşeler ve kenarlıklar bozulmadan panel büyüyebilir.

Aşağıdaki değerler kaynak sprite pikseli cinsinden **başlangıç önerileridir** (L, B, R, T). Sprite'ın gerçek crop sınırlarına göre ayarla; özellikle üzüm/yaprak süslemesi olan köşeleri mutlaka görsel test et.

| Sprite | L | B | R | T | Not |
|---|---:|---:|---:|---:|---|
| Büyük panel | 195 | 100 | 140 | 155 | Üst sol üzüm ve alt sağ yaprak tamamen köşede kalmalı |
| Küçük panel | 130 | 30 | 30 | 105 | Üst sol yaprağı koru |
| Renkli butonlar | 44 | 20 | 44 | 20 | Yuvarlak kenarlar değişmesin |
| Coin HUD | 100 | 20 | 48 | 20 | Sol taraftaki çizili coin esnemesin |
| Progress track | 24 | 10 | 24 | 10 | Uçları koru, uzunluğu değişebilir |

Panelin minimum boyutu sabit border'ların toplamından küçük olmamalı (Canvas PPU ve Image Pixels Per Unit Multiplier hesaba katılmalı). Bir panel farklı boyutlarda kötü görünüyorsa süslemeleri ayrı overlay sprite'lara ayır veya daha uygun küçük panel kullan. Yaprak ve üzüm süslemelerini orta stretch alanına sokma.

İkonlar, olta, kapatma butonu ve dekoratif görseller **Sliced değil, Simple + Preserve Aspect** olsun. İkonların doğal oranı korunsun; özellikle şişe ve olta kare alana zorla esnetilmesin.

### Progress bar

`progress_track` arka planının üzerine bağımsız bir dolgu yerleştir. `progress_example` görselindeki yeşil alanı temiz bir dolgu sprite'ı üretmek için referans alabilir veya paletten sade, yuvarlak uçlu yeni bir dolgu kullanabilirsin.

- `Image Type = Filled`, `Fill Method = Horizontal`, `Fill Origin = Left`.
- `fillAmount = Mathf.Clamp01(current / (float)max)`; max sıfırsa dolgu sıfır olsun.
- Yuvarlak uçların her yüzde değerinde korunması önemliyse maskeli dolgu veya genişliği dinamik Sliced bir fill kullan.
- Şarap için bordo, makine ve kova için yeşil; boş kısım sıcak bej.
- Yüzde veya `current / max` yazısı dinamik TextMeshPro olmalı.
- 0%, 1%, 50%, 99% ve 100% durumlarını kontrol et.

## 6. Tipografi ve genel layout

- Tüm yazıları TextMeshPro (TMP) ile oluştur; sprite içine yazı gömme.
- Başlıklarda hafif karakterli serif (ör. mevcut uygun font veya lisansı doğrulanmış Alegreya), gövde metninde sade bir sans-serif (ör. Inter, Noto Sans). Yeni font eklemek zorunlu değil; mevcut okunabilir fontu kullanabilirsin.
- Başlıklar: 28–34 px, semibold/bold. Normal metin: 20–24 px. İkincil açıklama: 16–19 px. HUD: 22–28 px. Bunlar 1920 × 1080 referans ölçüleridir.
- Metin: krem zeminlerde koyu ahşap, bordo/yeşil butonlarda açık krem. Koyu arka plan üzerinde okunurluk için ölçülü outline/shadow.
- Ana panel padding: 24–32 px; satırlar arası 8–12 px; ikon-metin arası 12–16 px. Genel olarak 8 px spacing sistemi.
- Canvas Scaler: `Scale With Screen Size`, Reference Resolution `1920 x 1080`, Match Width Or Height `0.5` (mevcut projeye göre uyarlanabilir).
- Anchor, Layout Group ve Layout Element kullan. Satır yüksekliği yaklaşık 80–96 px, ikon alanı 48–64 px, ana buton yüksekliği 42–52 px.
- Canvas'ı sabit piksel pozisyonlarıyla tek çözünürlüğe bağımlı kurma. Çok uzun metin ve büyük fiyat değerleri taşmasın.
- Üst üste ahşap çerçeve kullanma: bir ana dekoratif panel, içeride sade krem satırlar yeterli.

## 7. Oyun içi HUD

HUD oyun sırasında mümkün olduğunca boş kalsın. Yalnızca karar vermek için gerekli bilgiyi göster.

| Konum | İçerik | Görsel |
|---|---|---|
| Sol üst | Para | `hud_coin` + dinamik sayı (ikinci coin ikonu ekleme) |
| Sağ üst | Büyük şarap şişesi hedefi, `340 / 1000 L` örneği | Şişe ikonu + ince bordo progress bar |
| Alt sol | Kova içeriği, `8 / 20` örneği | Kova ikonu + kompakt doluluk barı veya sayı |
| Merkez | Küçük crosshair | Basit nokta; büyük çerçeve yok |
| Merkez altı | Etkileşim prompt'u | Küçük krem metin kartı veya sade okunabilir metin |

```text
[ coin 2,450 ]                          [ Grand Bottle  340 / 1,000 L ]
                                        [##########-------------------]

                                 ·
                            [ E ] Harvest

[ bucket  8 / 20 ]
[########----------]
```

Örnek değerler placeholder'dır. Gerçek HUD değerlerini mevcut oyun verilerinden al. Kova boşsa veya oyuncunun taşıma özelliği yoksa gereksiz detay gösterme. Ortadaki etkileşim prompt'u yalnızca geçerli etkileşim hedefi varsa görünsün. Input binding'i mevcut projeden al; örnekteki E tuşunu hardcode etme. Mouse ile etkileşim varsa uygun mouse prompt'u kullan.

## 8. Upgrade menüsü

Oyunun temel UI bileşenlerinden biri. Makine, üzüm bağı veya ilgili upgrade istasyonunda açılacak şekilde mevcut etkileşim sistemiyle bağla. Menü yalnızca gerekli upgrade'leri göstersin.

Büyük/küçük panel sprite'ını dış pencere olarak kullan, üstte başlık ve sağda `button_close`, içeride dinamik upgrade satırları. İçerik taşıyorsa ScrollRect kullan.

```text
┌───────────────────────────────────────────────────────────┐
│ VINEYARD UPGRADES                               2,450  ×  │
│                                                           │
│ [grapes] Grape Yield                 LVL 4                │
│          +2 grapes per harvest              [ 250 G ]     │
│                                                           │
│ [bucket] Bucket Capacity             LVL 2                │
│          +5 capacity                       [ 400 G ]      │
│                                                           │
│ [barrel] Press Speed                 LVL 3                │
│          +15% speed                        [ 600 G ]      │
└───────────────────────────────────────────────────────────┘
```

Her upgrade satırında şunlar bulunsun:

- Sol: upgrade ikonu (üzüm, kova, fıçı veya mevcut ilgili asset).
- Orta: upgrade adı, mevcut level, bir sonraki level'ın somut etkisi.
- Sağ: bordo upgrade butonu ve fiyatı; buton metni kısa ve okunaklı.
- Yeterli para yoksa disabled sprite ve anlaşılır bir durum (örn. `Not enough gold`).
- Max level ise fiyat yerine `MAX` veya check icon göster.
- Upgrade alındığında değerleri mevcut sistemden güncelle; küçük bir feedback ver. UI doğrudan para eksiltmesin veya level artırmasın; mevcut satın alma mekanizmasını çağırsın.

Üzüm toplama miktarı, yeniden yetişme süresi, taşıma kapasitesi, press/fermentation hızı gibi örnekler yalnızca projede var olan upgrade'lerle eşleştirilmeli. Sırf tasarımda yazdığı için yeni upgrade mantığı ekleme.

## 9. Üretim ve diğer menüler

### Press / Fermentation

Aynı `panel_small_vine` ve ortak bileşenleri kullan. Menüde makine adı, input miktarı, output miktarı, mevcut durum ve dinamik üretim progress bar'ı olsun. Projede manuel start/collect varsa yeşil butonla göster; otomatik çalışan makineye yeni bir start zorunluluğu ekleme. Durum metinleri örneğin `Waiting for grapes`, `Processing`, `Ready to collect`.

### Büyük şarap şişesi

HUD'da küçük bir genel progress bar; şişeye yakından bakıldığında mevcut interaction sistemini kullanarak detay gösterilebilir. Büyük şişenin 3D modelindeki doluluk zaten varsa UI bununla tutarlı olmalı. İki ayrı değer kaynağı oluşturma.

### Fishing / Inventory (varsa)

Ayrı olta görselini `icon_fishing_rod` olarak import et. `Image Type = Simple`, `Preserve Aspect = true`. Şeffaf kenarlarını gerekirse kırp. Geniş en-boy oranı nedeniyle küçük ikon yuvasında diagonal yerleşimi ve okunurluğu kontrol et. Mevcut hotbar/inventory/fishing upgrade alanında kullan. Fishing sistemi yoksa yeni minigame veya inventory sistemi geliştirme.

### Tooltip / bildirim

Kısa bilgi için `tooltip` veya sade krem kart kullan. Satın alma başarısı, kapasite dolu, yetersiz para gibi mesajlar kısa ve küçük olsun. Sürekli modal açma; HUD'ı dekoratif bildirimlerle doldurma.

## 10. Yeniden kullanılabilir bileşenler

| Prefab önerisi | İçerik |
|---|---|
| `UI_Panel_Large` / `UI_Panel_Small` | Sliced panel, title, content root, close |
| `UI_Button_Primary` | Bordo sprite, TMP label, Button |
| `UI_Button_Success` | Yeşil sprite, TMP label, Button |
| `UI_Button_Secondary` | Krem sprite, TMP label, Button |
| `UI_ProgressBar` | Track, dinamik fill, value label |
| `UI_ResourceDisplay` | Icon, value label (coin HUD için hazır sprite) |
| `UI_UpgradeRow` | Icon, title, description, level, price, button |
| `UI_InteractionPrompt` | Key/mouse binding ve action label |
| `UI_Tooltip` | Küçük mesaj veya açıklama |

Unity uGUI + TMP kullanıldığı varsayılmıştır. Proje zaten UI Toolkit kullanıyorsa mevcut yapıyı durduk yere uGUI'ye taşıma; görsel prensipleri ve 9-slice karşılıklarını o sisteme uygula. Ortak renk/font/spacing değerlerini mevcut tema altyapısında tut; gerekiyorsa küçük bir theme ScriptableObject ekle, gereksiz framework kurma.

## 11. Etkileşim ve multiplayer

- Hover: hafif aydınlanma; pressed: hafif koyulaşma ve isteğe bağlı 1–2 px hareket. Disabled: gri ve `interactable = false`.
- Menü animasyonu istenirse 120–180 ms hafif fade/scale yeterli; sürekli bounce, glow, particle veya ağır efekt kullanma.
- Dekoratif Image ve TMP bileşenlerinde gereksiz `Raycast Target` özelliğini kapat.
- FPS menü açılınca mevcut input/cursor yönetimi ile mouse serbest kalsın; kapanınca önceki durum geri gelsin. Escape mevcut input sistemi ile menüyü kapatabilsin.
- Co-op oyun menü açıldığında global olarak durmasın; `Time.timeScale = 0` kullanma.
- UI yalnızca local oyuncunun input'unu ve yerel ekranını yönetir. Paylaşılan para, upgrade ve şişe durumunda mevcut host/server otoritesini koru.
- Upgrade butonu mevcut yetkili satın alma isteğini çağırmalı. Host doğrulaması sonucu gelmeden başarıyı kesinleşmiş gibi gösterme; çift tıklama/aynı anda satın alma durumunda mevcut sistemle tutarlı davran.
- Oyuncu HUD'ını her frame yeniden oluşturma; mümkünse mevcut event/data binding mekanizmasıyla değişen değerleri güncelle. Event aboneliklerini doğru temizle.

## 12. Uygulama sırası ve kabul kriterleri

1. Mevcut proje UI'ını ve gameplay entegrasyonlarını incele; hangi ekranların gerçekten gerekli olduğunu belirle.
2. Minimal sheet ve varsa olta görselini import et; sprite rect'lerini ve border'ları kontrol et.
3. Ortak button, panel, progress bar, resource display ve upgrade row prefab'larını oluştur.
4. HUD'ı sadeleştir ve mevcut runtime verilerine bağla.
5. Upgrade menüsü ve mevcut üretim menülerini ortak prefab'larla yenile.
6. Mevcut input, multiplayer, prefab referansları ve UI davranışlarını koruyarak test et.

Tamamlanma kriterleri:

- [ ] Sheet bir bütün olarak UI'a eklenmemiş; bağımsız sprite'lar kullanılıyor.
- [ ] Panel ve butonların köşeleri büyütülünce bozulmuyor; süslemeler esnemiyor.
- [ ] Progress bar gerçek veriye bağlı ve tüm doluluk durumlarında doğru görünüyor.
- [ ] Metinler TMP veya mevcut UI sisteminin dinamik metin bileşeniyle oluşturuluyor.
- [ ] HUD sade; FPS görüşünü gereksiz yere kapatmıyor.
- [ ] 1920×1080, 1280×720 ve mümkünse 2560×1440 ile 3440×1440 çözünürlüklerinde taşma yok.
- [ ] Host ve client ekranında shared/local değerler doğru; menü açılması diğer oyuncuları durdurmuyor.
- [ ] Yetersiz para, max level, boş kova, dolu kova ve makine hazır durumları anlaşılır.
- [ ] Mevcut gameplay, network ve input fonksiyonları bozulmamış; yeni console hatası yok.
- [ ] Yapılan değişiklikler, yeni prefab'lar ve test edilemeyen noktalar kısaca raporlanmış.

**Son tasarım kuralı:** Arayüzü olduğundan daha büyük, süslü veya karmaşık yapma. Öncelik işlevsellik ve okunurluk. Ahşap/şarap/farm karakteri az sayıda tutarlı sprite, ikon ve renk ile verilmeli.
