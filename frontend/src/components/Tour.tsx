import { useQuery } from '@tanstack/react-query'
import { X } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { api, type Course, type UserRole } from '../api'
import { Button } from './ui'

/** to: tur bu adımda kullanıcıyı o sayfaya götürür; 'course' = sınavı olan ilk dersin sayfası, 'exam:N' = o dersin tamamlanmış sınavının sihirbaz N. adımı, 'report' = o sınavın raporu. */
interface Step {
  title: string
  text: string
  to?: string
  /** Sayfada vurgulanacak düğme/panel metinleri; '^' ile başlayan metin "ile başlayan", 'css:' ile başlayan CSS seçicidir. Bulunamayan sessizce atlanır. */
  target?: string[]
}

const END: Step = { title: 'Tur her zaman açık', target: ['Hızlı Tur'], text: 'Üst çubuktaki "Hızlı Tur" düğmesiyle bu turu istediğiniz zaman yeniden açabilirsiniz.', to: '/' }

const STEPS: Record<UserRole, Step[]> = {
  Instructor: [
    { title: 'Hoş geldiniz', target: ['css:a[href^="/dersler/"]'], to: '/', text: 'Bu sistem sınav sonuçlarınızı yükler, öğrenme çıktılarına göre analiz eder ve değerlendirme raporunu hazırlar. Tur sizi sayfalarda gezdirecek. Ana sayfada verdiğiniz dersler listelenir; bir derse tıklayarak içine girersiniz.' },
    { title: 'Yeni ders ekleme', target: ['Yeni Ders Ekle'], to: '/', text: 'Listede olmayan bir ders için sağ alttaki "Yeni Ders Ekle" ile dersi açarsınız; ders hemen aktiftir. Dersin sayfasındaki "Pasife Al" ile gerekçe yazarak dersi pasife çekebilirsiniz; pasif derse sınav girilmez.' },
    { title: 'Ders sayfası ve sınav oluşturma', target: ['^Final', '^Bütünleme', '^Vize'], to: 'course', text: 'Bir dersin sayfasında Vize, Final ve Bütünleme sınavı oluşturursunuz; sınav kartına tıklayınca Yeni Sınav Girişi, Sınavı Düzenle, Sınavı Sil, Sınav Kağıdını Görüntüle ve Analiz seçenekleri açılır. Sınav biçimi çoktan seçmeli, açık uçlu (klasik) ya da karma olabilir. Aynı türden ikinci sınav (ör. Final 2) gerekçeyle açılır. Bütünleme yalnız vize+final sonucu DC ve altı olan öğrenciler için geçerlidir.' },
    { title: 'Dönem durumu', target: ['Dönem Değerlendirme'], to: 'course', text: 'Dersler akademik yıl ve dönemine (Güz/Bahar) bağlıdır. Dönem fakülte tarafından açılır; kapalı ya da arşivlenmiş dönemin dersi "salt okunur" görünür: raporlar açılır ama sınav girişi, düzenleme ve silme yapılamaz. Bahar dersi için dönem açılmadan sınav yükleyemezsiniz.' },
    { title: 'Sınav sihirbazı: dosyalar ve cevap anahtarı', target: ['Optik Okuyucu', 'Sınıf Listesi', 'Soru Kağıdı', 'Kitapçık Ekle', 'Kayıtlı durum', 'Değiştirmeden Devam Et'], to: 'exam:1', text: 'Sınav 5 adımda tamamlanır. Çoktan seçmelide 1. adımda optik okuyucu çıktısını (.txt, kitapçık başına bir dosya) ve sınıf listesini (.xlsx; NO ve IO şubelerini tek seçimde birlikte seçebilirsiniz, en çok 2) yüklersiniz. Soru Kağıdı kutusunda Kitapçık A, B ve "Kitapçık Ekle" ile F\'ye kadar her kitapçığa ayrı kâğıt (PDF, Word ya da resim) yüklenir; kâğıt yüklemek isteğe bağlıdır. 2. adımda cevap anahtarı optik dosyasının ilk satırından okunur, iptal soruda birden çok şık doğru sayılabilir. Kâğıdı yüklediyseniz yapay zekâ anahtarı okuyup öğrenme çıktılarını önerebilir.' },
    { title: 'Açık uçlu ve karma sınav', target: ['Cevap Anahtarı', 'Maksimum Puan', 'Puanları Eşit Dağıt', 'Uygula'], to: 'exam:2', text: 'Açık uçlu sınavda 1. adımda yalnız sınıf listesi yüklenir; 2. adımda soru sayısı ve puanları (eşit dağıtım ya da tek tek) belirlersiniz; 3. adımda öğrenci puanlarını tek tek ya da Excel ile girersiniz ("Şablonu İndir", doldur, "Excel Yükle"; boş hücre değiştirilmez, puanı olmayan öğrenci girmedi sayılır). Karma sınavda çoktan seçmeliler optikten okunur, klasik sorular için sayıyı ve numaralarını siz seçersiniz (ör. 3. ve 7. sorular klasik olabilir); klasik puanlar yine Excel ile girilir.' },
    { title: 'Sınav sihirbazı: eşleştirme, notlar, çıktılar', target: ['Herkese Aynı Not', 'Bonus Ekle', 'Yalnız sınava girmeyenleri göster', 'Ek Notlar'], to: 'exam:4', text: '3. adımda numarası yanlış kodlanan öğrenciler listeyle eşleştirilir; sınava girmeyenleri numara ya da adla arayabilir, numara, ad ve optik harfini kalemle düzeltebilirsiniz. 4. adım Not Düzenleme: ham puan, ek notlar (proje, ödev, quiz, uygulama), arama ve "yalnız sınava girmeyenler" süzgeci vardır; "Herkese Aynı Not" ile seçili öğrencilere tek seferde aynı not yazılır, bonus önizlemeli verilir ve Excel yükledikten sonra her öğrencinin harf notunun önce→sonra değişimi görünür. 5. adımda her soru bir öğrenme çıktısına bağlanır (elle ya da "Yapay Zeka ile Eşleştir"), bir soru birden çok çıktıya bağlanabilir ve sonuçlar kesinleşir.' },
    { title: 'Sınavı düzenleme', target: ['Kayıtlı durum', 'Değiştirmeden Devam Et', 'Yükle ve İlerle'], to: 'exam:1', text: 'Tamamlanmış bir sınavda "Sınavı Düzenle" dediğinizde en son kayıtlı hal korunur: 1. adımda "Kayıtlı durum" kutusu öğrenci sayısını, kitapçıkları ve yüklü kâğıdı gösterir, dosya seçmeden "Değiştirmeden Devam Et" ile ilerlersiniz. Yalnız optik dosyasını yenilerseniz kayıtlı sınıf listesi korunur. Sonuçları kesinleşmiş sınavda her değişiklik için gerekçe yazmanız zorunludur; gerekçe boşsa sayfa kırmızı uyarıyla bunu belirtir ve değişiklik işlem kaydına yazılır.' },
    { title: 'Rapor ve indirme', target: ['İndir', 'Sınav Kağıdını Göster', 'Yazdır', 'Yüksek başarı', 'Şık Bazlı Seçenek Dağılımı'], to: 'report', text: 'Tamamlanan sınavın raporu yıl, dönem, bölüm ve öğretim elemanı üst bilgisiyle gelir; soru ve öğrenme çıktısı başarıları görünür. Sağ üstteki tek "İndir" düğmesine tıklayınca açılan listeden PDF, Excel ya da Word biçimini seçersiniz. "Sınav Kağıdını Göster" yüklediğiniz soru kâğıdını (PDF, Word ya da görsel) sağ panelde açar. Şık Bazlı Seçenek Dağılımı\'nda soru adına tıklarsanız yalnız o sorunun metni açılır. Öğrenci incelemesinin üstündeki düğmeler yüksek, orta ve düşük başarıyı temsil eden örnek kâğıtları açar.' },
    { title: 'İyileştirme planı ve önceki yıllar', target: ['Değerlendirme ve İyileştirme', 'Yapay Zekâdan Öneri Al', 'Alınan iyileştirme önlemleri'], to: 'report', text: 'Raporun en altında değerlendirmenizi yazar, yapay zekâ önerilerinden ekleyebilirsiniz. Aynı dersin önceki sınav ve yıllardaki planları, o sınavın sonucuyla birlikte görünür; önlemlerinizin bu sınavdaki etkisini (ortalama ve geçme oranı farkı) buradan izlersiniz.' },
    { title: 'Kâğıt seçme', target: ['En iyi 3 kâğıt', 'En kötü 3 kâğıt'], to: 'report', text: 'Raporun Öğrenci Performans İncelemesi bölümünde "En iyi 3 kâğıt" ya da "En kötü 3 kâğıt" düğmesiyle puana göre sıralı kâğıtları listeleyebilir, sayıyı (2, 4…) istediğiniz gibi değiştirebilirsiniz.' },
    { title: 'Analizi gönderme', target: ['Analiz Gönderme', 'Analizi Gönder'], to: 'report', text: 'Değerlendirme ve iyileştirme planını yazdıktan sonra analiz raporu sayfasının altındaki "Analiz Gönderme" bölümünden analizi bölüm başkanına gönderirsiniz. Başkan eksik bir analizi talep ederse talep burada görünür; gönderince kapanır. Ders sayfasının üstündeki "İşlem Geçmişi" düğmesiyle açılan panelde yalnız bu dersin ve yardımcılarınızın işlemleri yer alır.' },
    { title: 'Soru bankası', target: ['Soru Bankasını Göster'], to: 'course', text: 'Ders sayfasındaki Soru Bankası, dersin yıllar içindeki sorularını başarılarıyla listeler. Bir soruya kod (ör. LIMIT-03) verirseniz farklı sınav ve yıllardaki aynı kodlu sorular aynı soru sayılır; kodu seçince başarısını yıllara göre yan yana görürsünüz. Listedeki bir satıra tıklarsanız yalnız o sorunun metni açılır.' },
    { title: 'Yardımcı atama', target: ['Yardımcı Ata', 'İşlem Geçmişi'], to: 'course', text: 'Ders sayfasının üstündeki "Yardımcı Ata" ayrı bir sayfa açar. Bölümünüzden bir araştırma görevlisi seçip atarsınız; onay beklemez, işlem kayıtlarına yazılır. Yardımcı dersi kendi panosunda "Yardımcı · sorumlu adı" rozetiyle görür ve sınav girişi yapabilir. Yeni öğrenme çıktısını yalnız dersin sorumlusu ekler.' },
    { title: 'Çöp kutusu', target: ['css:main h1'], to: '/cop-kutusu', text: 'Sildiğiniz ders ve sınavlar burada 30 gün saklanır; bu süre içinde geri alabilirsiniz. Sınavı silerken gerekçe yazarsınız; gerekçe işlem kaydına girer.' },
    END,
  ],
  DepartmentHead: [
    { title: 'Hoş geldiniz', target: ['İndir', 'Ayrıntılı Excel'], to: '/genel-bakis', text: 'Genel Bakış sayfasında bölümünüzün derslerini yıla göre görür, başarı oranlarını karşılaştırırsınız. "Excel İndir" ile bölüm raporunu alabilirsiniz; toplu rapor olduğu için öğrenci kimliği içermez. Tur sizi paneldeki sayfalarda gezdirecek.' },
    { title: 'Bölüm Dersleri', target: ['Bölüm Dersleri', 'Ders ara', 'Öğretim Elemanı Ekle'], to: '/bolum-dersleri', text: 'Akademik yılı seçip bölümün tüm derslerini görürsünüz. Üstteki arama kutusu ders kodu, ders adı ve öğretim elemanı adıyla (aksan ve büyük/küçük harf fark etmez) süzer; öğretim elemanı düğmesine tıklayınca yalnız onun dersleri listelenir. Her ders mutlaka bir öğretim elemanına atanmalıdır; hocası olmayan ders varsa sayfanın üstünde kırmızı uyarı çıkar. İsterseniz ikinci bir öğretim elemanı da eklersiniz.' },
    { title: 'Bologna aktarımı', target: ["Bologna'dan Dersleri Getir"], to: '/bolum-dersleri', text: '"Bologna\'dan Dersleri Getir" önizlemeyi açar: yeni, değişmiş ve aynı dersler listelenir. Yeni derslerin öğretim elemanı geçen yıl aynı dersi verenden otomatik gelir; geçen yıl verilmemiş yeni derste öğretim elemanı seçmeniz zorunludur. Aktarmak için gerekçe yazarsınız (işlem kaydına girer). Sınavı girilmiş dersin öğrenme çıktıları, soru eşleşmeleri bozulmasın diye değiştirilmez.' },
    { title: 'Onay Talepleri', target: ['Onay Talepleri'], to: '/sifre-talepleri', text: 'Bölümünüzdeki öğretim elemanlarının şifre sıfırlama talepleri burada onayınızı bekler; derslerin yardımcıları da burada listelenir. Şifre taleplerinde talebin IP bilgisini görür, kişiyle teyit ettikten sonra onaylarsınız; talepler 3 gün sonra kendiliğinden geçersiz olur.' },
    { title: 'Analiz Durumu', target: ['Analiz Durumu', 'css:main input', 'css:main select'], to: '/analiz-durumu', text: 'Öğretim elemanlarının gönderdiği analizleri ve henüz göndermeyenleri görürsünüz. Arama kutusuyla ders ya da hoca bulur, "Gönderilenler / Gönderilmeyenler" süzgeciyle ayırır, tarihe göre yeniden ya da eskiden sıralarsınız. Analizi eksik bir ders için ders sayfasından "Analiz İste" ile talep açarsınız. Öğrenci adı, numarası ve puanları size gösterilmez; yalnız toplu analiz görünür.' },
    { title: 'MÜDEK', target: ['MÜDEK'], to: '/mudek', text: 'MÜDEK sayfası program çıktılarının (PÇ) başarısını, derslerin öğrenme çıktılarının PÇ ilişkisi üzerinden hesaplar. PÇ ilişkisi tanımlı olmayan dersler hesaba girmez; bunlar sayfanın altındaki uyarıda ders kodlarıyla sayılır. Dersin raporundan kayıtlı iyileştirme önlemleri ve sonraki yıldaki etkileri de burada izlenir.' },
    { title: 'İşlem Kayıtları', target: ['İşlem Kayıtları', 'Excel İndir'], to: '/islem-kayitlari', text: 'Bölümünüzle ilgili işlemler (ders aktif/pasif, atama, analiz gönderme ve talepleri, kesinleşen sonuçlar) burada kayıtlıdır; öğrenci düzeyindeki puan düzeltmeleri size gösterilmez.' },
    END,
  ],
  Dean: [
    { title: 'Hoş geldiniz', target: ['İndir', 'Ayrıntılı Excel'], to: '/genel-bakis', text: 'Genel Bakış sayfasında fakültenizin bölümlerini ve derslerini yıla göre görürsünüz. "Excel İndir" ile fakülte ya da seçili bölüm raporunu alabilirsiniz (öğrenci kimliği içermez). Tur sizi paneldeki sayfalarda gezdirecek.' },
    { title: 'Fakülte Yönetimi: dönemler', target: ['Yeni Dönem Aç', 'Kapat', 'Dönem verilerini göster'], to: '/fakulte-yonetimi', text: 'Dönemler yıla göre gruplu kartlarda görünür: güncel dönem üstte, arşiv ayrı bölümdedir. "Yeni Dönem Aç" gerekçe ister; açınca dönem kurulum sayfasına gidersiniz. Dönemi Kapalı yaparsanız dersleri salt okunur olur; arşivlenmiş dönemi gerekçe yazarak arşivden çıkarırsınız (admin tüm fakülteler için arşivlediyse yalnız admin çıkarır). Arşivdeki dönemde "Dönem verilerini göster" o dönemin derslerini listeler, ders adına tıklayınca salt okunur ders sayfası açılır. Bahar dersleri, siz Bahar dönemini açana kadar sınav girişine kapalıdır.' },
    { title: 'Dönem kurulumu', target: ['Yeni Dönem Aç', 'Dönemler ve Arşiv'], to: '/fakulte-yonetimi', text: 'Yeni dönem kurulumu iki adımdır. 1. adım Optik Form: fakültenin aktif formunu geçmiş şablonlardan seçersiniz. 2. adım Harf Notu Aralığı: "Geçmiş formatı kullan" listesi formu doldurur, yürürlük dönemi yeni dönemdir; kaydedince "Tamam" adımına geçer, istemezseniz "Kaydetmeden geç" ile mevcut kural geçerli kalır.' },
    { title: 'Optik Formlar', target: ['Optik Formlar', 'Optik Form Değişiklik Talepleri', 'Fakültemin Aktif Optik Formu'], to: '/optik-formlar', text: 'Fakültenin optik form şablonlarını burada tanımlarsınız: her alanın sütun aralığı renkli kutularla ayarlanır. İsteğe bağlı "Ek Alan" için hazır türler var (Kimlik No, Salon, Sıra No, Grup/Şube, Ders Kodu); her türün adı, sütun sayısı ve değer biçimi belli, uymayan değer yüklemede uyarı verir. Alan rapora sütun olarak girer.Fakültenizin aktif formunu (ortak şablonlar dahil) üstteki kartta onay beklemeden, gerekçe yazarak seçersiniz. Yöneticinin gönderdiği şablon değişiklikleri aynı sayfada onayınızı bekler.' },
    { title: 'Notlandırma', target: ['Notlandırma', 'Kural Sürümleri'], to: '/notlandirma', text: 'Vize/final ağırlıklarını, geçme eşiğini, ÖÇ hedefini ve harf notu ölçeğini burada düzenlersiniz. Kaydedince yalnız fakülteye özel kural oluşur; kapatılan dönemlerde o andaki kural dondurulur. Sayfanın altındaki Kural Sürümleri her değişikliği yürürlük tarihiyle listeler.' },
    { title: 'İşlem Kayıtları', target: ['İşlem Kayıtları', 'Excel İndir'], to: '/islem-kayitlari', text: 'Yapılan tüm değişiklikleri gerekçeleriyle buradan izleyebilirsiniz.' },
    END,
  ],
  Admin: [
    { title: 'Hoş geldiniz', target: ['Yeni Kullanıcı'], to: '/yonetim', text: 'Yönetim sayfasında kullanıcıları, fakülte ve bölüm yapısını, dönemleri ve sistem ayarlarını sekmelerle yönetirsiniz. Tur sizi sayfalarda gezdirecek.' },
    { title: 'Kullanıcılar ve hesaplar', target: ['Yeni Kullanıcı'], to: '/yonetim', text: 'Yeni Kullanıcı ile hesap açarsınız; öğretim elemanı rolü olup adı "Arş. Gör." ile başlayan hesaplar araştırma görevlisi olarak yardımcı atanabilir. Geçici şifre e-postayla gider, kullanıcı ilk girişte kendi şifresini belirler. Bölüm başkanlarının şifre sıfırlama talepleri yalnız sizde onaylanır. Bir hesabın birden çok rolü olabilir; o kullanıcı girişte panel seçer ve üst çubuktan panel değiştirir.' },
    { title: 'Genel Bakış', target: ['Genel Bakış', 'Ayrıntılı Excel'], to: '/genel-bakis', text: 'Tüm fakülte ve bölümlerin derslerini ve sınav sonuçlarını buradan izlersiniz; "Excel İndir" ile toplu rapor alırsınız (öğrenci kimliği içermez).' },
    { title: 'Optik formlar ve notlandırma', target: ['Optik Formlar', 'Notlandırma'], to: '/optik-formlar', text: 'Optik form şablonlarını burada düzenlersiniz; değişiklikler dekan onayına gider. Notlandırma yönetmeliği de üst çubuktaki Notlandırma sayfasındadır.' },
    { title: 'İşlem Kayıtları', target: ['İşlem Kayıtları'], to: '/islem-kayitlari', text: 'Tüm değişiklikleri izleyin. Gerekçe yazarak bir kullanıcının hesabına da geçebilirsiniz; işlemler sizin adınıza kaydedilir ve üstte kırmızı bir şeritle hatırlatılır.' },
    END,
  ],
}

const stepKey = 'sds-tour-step'
const storedStep = () => {
  try {
    const n = Number(sessionStorage.getItem(stepKey))
    return Number.isInteger(n) && n >= 0 ? n : 0
  } catch {
    return 0
  }
}
const storeStep = (n: number | null) => {
  try {
    if (n === null) sessionStorage.removeItem(stepKey)
    else sessionStorage.setItem(stepKey, String(n))
  } catch {
    /* depolama kapalı: sayfa değişince tur ilk adımdan başlar */
  }
}

/** Tur sürerken sayfa değişse de (yeni Layout) açık kalsın diye. */
export const tourActive = () => {
  try {
    return sessionStorage.getItem(stepKey) !== null
  } catch {
    return false
  }
}
export const startTour = () => storeStep(0)

const norm = (t: string) => t.toLocaleLowerCase('tr-TR').replace(/\s+/g, ' ').trim()

/** Metne göre öğe bulur: kendi metin düğümünde geçen en içteki öğe, varsa en yakın tıklanabilir atası. */
function findTarget(q: string): HTMLElement | null {
  if (q.startsWith('css:')) {
    const el = document.querySelector<HTMLElement>(q.slice(4))
    return el && el.getBoundingClientRect().width > 4 ? el : null
  }
  const prefix = q.startsWith('^')
  const want = norm(prefix ? q.slice(1) : q)
  for (const el of document.querySelectorAll<HTMLElement>('body *')) {
    if (el.closest('[aria-label="Hızlı tur"]')) continue
    const own = Array.from(el.childNodes).filter((n) => n.nodeType === 3).map((n) => n.textContent ?? '').join(' ')
    const attr = el.getAttribute('aria-label') ?? el.getAttribute('placeholder') ?? ''
    const t = norm(own || attr)
    if (!t || !(prefix ? t.startsWith(want) : t.includes(want))) continue
    const host = el.closest<HTMLElement>('button, a, label, summary, [role="tab"]') ?? el
    const r = host.getBoundingClientRect()
    if (r.width > 4 && r.height > 4) return host
  }
  return null
}

/** Adımın hedeflerini bulup ekranda konumlarını izler; ilkini görünür alana kaydırır. */
function useHighlights(targets: string[] | undefined, step: number, where: string): DOMRect[] {
  const [rects, setRects] = useState<DOMRect[]>([])
  useEffect(() => {
    let scrolled = false
    const tick = () => {
      const els = (targets ?? []).map(findTarget).filter((e): e is HTMLElement => !!e)
      if (!scrolled && els[0]) {
        scrolled = true
        els[0].scrollIntoView({ block: 'center', behavior: 'smooth' })
      }
      setRects((old) => {
        const next = els.map((e) => e.getBoundingClientRect())
        const same = old.length === next.length && old.every((o, k) => Math.abs(o.top - next[k].top) < 1 && Math.abs(o.left - next[k].left) < 1 && Math.abs(o.width - next[k].width) < 1 && Math.abs(o.height - next[k].height) < 1)
        return same ? old : next
      })
    }
    tick()
    const id = window.setInterval(tick, 400)
    window.addEventListener('scroll', tick, true)
    window.addEventListener('resize', tick)
    return () => {
      window.clearInterval(id)
      window.removeEventListener('scroll', tick, true)
      window.removeEventListener('resize', tick)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [step, where])
  return rects
}

/** Tur açıkken kullanıcıyı sayfalarda gezdirir; her sayfa kendi Layout'unu kurduğundan adım sessionStorage'da taşınır. */
export function Tour({ role, onClose }: { role: UserRole; onClose: () => void }) {
  const steps = STEPS[role]
  const navigate = useNavigate()
  const loc = useLocation()
  const here = loc.pathname + loc.search
  const [i, setI] = useState(() => Math.min(storedStep(), steps.length - 1))
  const courses = useQuery({ queryKey: ['courses', 'all'], queryFn: () => api.get<Course[]>('/courses'), enabled: role === 'Instructor' })
  // Sihirbaz ve rapor adımları için tamamlanmış ilk sınavı bulur (yalnız okunur, hiçbir şey değiştirmez).
  const sample = useQuery({
    queryKey: ['tour-sample', courses.data?.map((c) => c.id).join(',')],
    enabled: !!courses.data,
    queryFn: async () => {
      for (const c of (courses.data ?? []).slice(0, 12)) {
        const d = await api.get<{ exams?: { id: number; isCompleted: boolean }[] }>(`/courses/${c.id}`)
        const e = d.exams?.find((x) => x.isCompleted)
        if (e) return { courseId: c.id, examId: e.id }
      }
      return null
    },
  })
  const last = i === steps.length - 1

  const route = (to?: string): string | null => {
    if (!to) return null
    const courseId = sample.data?.courseId ?? courses.data?.[0]?.id
    if (to === 'course') return courseId ? `/dersler/${courseId}` : null
    if (to === 'report') return sample.data ? `/sinavlar/${sample.data.examId}/rapor` : courseId ? `/dersler/${courseId}` : null
    if (to.startsWith('exam:')) return sample.data ? `/sinavlar/${sample.data.examId}/giris?adim=${to.slice(5)}` : courseId ? `/dersler/${courseId}` : null
    return to
  }
  const go = (k: number) => {
    storeStep(k)
    setI(k)
    const target = route(steps[k].to)
    // Sihirbaz aynı sayfada kalıp yalnız ?adim=N değişince adımını değiştirmez; bu yüzden sihirbazdan sihirbaza tam yüklenir.
    if (target && target !== here) {
      if (target.includes('/giris?adim=') && here.includes('/giris')) window.location.assign(target)
      else navigate(target)
    }
  }
  // Veri geç yüklenirse (ilk açılışta örnek sınav henüz bilinmiyorsa) adımın sayfasına sonradan geçilir.
  useEffect(() => {
    const target = route(steps[i].to)
    if (target && target !== here && sample.data && steps[i].to !== undefined && /^(exam:|report)/.test(steps[i].to ?? '')) navigate(target)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sample.data])

  const rects = useHighlights(steps[i].target, i, here)
  // Vurgulanan öğe kartın altında kalacaksa kart sağ alta geçer.
  const cardRight = rects.some((r) => r.left < 440 && r.bottom > window.innerHeight - 420)
  const close = () => {
    storeStep(null)
    onClose()
  }

  return (
    <>
      {rects.map((r, k) => (
        <div
          key={k}
          aria-hidden
          className="pointer-events-none fixed z-40 animate-pulse rounded-lg"
          style={{ left: r.left - 4, top: r.top - 4, width: r.width + 8, height: r.height + 8, boxShadow: k === 0 ? '0 0 0 4px #f59e0b, 0 0 0 9999px rgba(15,23,42,.35)' : '0 0 0 4px #f59e0b' }}
        />
      ))}
    <div role="dialog" aria-label="Hızlı tur" className={`no-print fixed bottom-4 ${cardRight ? 'right-4' : 'left-4'} z-50 flex h-[min(25rem,calc(100vh-2rem))] w-[min(26rem,calc(100vw-2rem))] flex-col rounded-xl border border-gray-200 bg-white p-5 shadow-2xl`}>
      <div className="mb-2 flex items-start justify-between gap-3">
        <div>
          <div className="text-xs text-gray-500">
            Hızlı tur · {i + 1}/{steps.length}
          </div>
          <h3 className="text-base font-semibold">{steps[i].title}</h3>
        </div>
        <button onClick={close} className="rounded p-1 hover:bg-gray-100" aria-label="Turu kapat">
          <X className="size-4" />
        </button>
      </div>
      {/* Kart sabit boyda, metin kendi içinde kayar: düğmeler adımdan adıma yerinde durur. */}
      <p className="min-h-0 flex-1 overflow-y-auto text-sm leading-relaxed text-gray-700">{steps[i].text}</p>
      <div className="mt-4 flex shrink-0 items-center justify-end gap-2">
        <Button variant="secondary" onClick={close}>
          Kapat
        </Button>
        <Button variant="secondary" onClick={() => go(i - 1)} disabled={i === 0}>
          Geri
        </Button>
        <Button onClick={() => (last ? close() : go(i + 1))} className="w-20">{last ? 'Bitir' : 'İleri'}</Button>
      </div>
    </div>
    </>
  )
}

const seenKey = (userId: number) => `sds-tour-seen-${userId}`

/** Kullanıcı turu daha önce kapattı mı (depolama kapalıysa görmemiş sayılır). */
export function tourSeen(userId: number): boolean {
  try {
    return localStorage.getItem(seenKey(userId)) === '1'
  } catch {
    return false
  }
}

export function markTourSeen(userId: number) {
  try {
    localStorage.setItem(seenKey(userId), '1')
  } catch {
    /* depolama kapalı: tur bir sonraki girişte yeniden açılır */
  }
}
