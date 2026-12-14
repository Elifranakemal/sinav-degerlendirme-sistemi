import { Link } from 'react-router-dom'

/**
 * KVKK aydınlatma metni (6698 sayılı Kanun md. 10). Sistemin gerçekte işlediği verilere göre yazılmış taslaktır;
 * yayına almadan önce üniversitenin hukuk birimi ve KVKK irtibat kişisi onaylamalıdır.
 */
export default function PrivacyPage() {
  return (
    <div className="min-h-screen bg-gray-50 px-6 py-10">
      <article className="mx-auto max-w-3xl space-y-5 rounded-2xl border border-gray-200 bg-white p-8 text-sm leading-relaxed text-gray-700">
        <h1 className="text-2xl font-semibold text-gray-900">Kişisel Verilerin Korunması Aydınlatma Metni</h1>
        <p className="rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-800">Taslak: üniversitenin hukuk birimi onayından sonra yürürlüğe girer.</p>

        <section>
          <h2 className="mb-1 font-semibold text-gray-900">Veri sorumlusu</h2>
          <p>Sınav Başarısı Analiz ve Değerlendirme Sistemi'nde işlenen kişisel verilerin sorumlusu Selçuk Üniversitesi'dir.</p>
        </section>

        <section>
          <h2 className="mb-1 font-semibold text-gray-900">İşlenen veriler</h2>
          <ul className="list-disc space-y-1 pl-5">
            <li>Personel: ad soyad, kurumsal e-posta, görev ve bölüm/fakülte bilgisi, sistemde yaptığı işlemlerin kaydı (tarih, işlem, eski/yeni değer, gerekçe).</li>
            <li>Öğrenci: öğrenci numarası, ad soyad, sınava katılım ve girmeme nedeni, optik form işaretlemeleri, soru puanları, ek notlar (proje, ödev, quiz) ve sınav sonuçları.</li>
          </ul>
        </section>

        <section>
          <h2 className="mb-1 font-semibold text-gray-900">Amaç ve hukuki sebep</h2>
          <p>
            Veriler; sınav sonuçlarının hesaplanması, ders ve program öğrenme çıktılarının değerlendirilmesi, eğitim kalitesinin iyileştirilmesi ve not
            değişikliklerinin denetlenebilmesi amacıyla, yükseköğretim mevzuatından doğan yükümlülüklerin yerine getirilmesi (KVKK md. 5/2-ç) ve
            kamu kurumu olarak görevin ifası kapsamında işlenir.
          </p>
        </section>

        <section>
          <h2 className="mb-1 font-semibold text-gray-900">Aktarım</h2>
          <p>
            Veriler üniversite dışına aktarılmaz. Yapay zekâ destekli öneriler için yalnız sınav soru kağıdı, öğrenme çıktıları ve kimlik içermeyen toplu
            istatistikler (soru başarı oranı, şık dağılımı) yapay zekâ hizmet sağlayıcısına gönderilir; öğrenci adı, numarası ya da bireysel notu gönderilmez.
          </p>
        </section>

        <section>
          <h2 className="mb-1 font-semibold text-gray-900">Saklama ve güvenlik</h2>
          <p>
            Sınav verileri, akademik kayıtların saklanmasına ilişkin mevzuatta öngörülen süre boyunca saklanır; dönem kapatıldığında salt okunur olur.
            Silinen ders ve sınavlar 30 gün içinde geri alınabilir, sonra kalıcı silinir. Veritabanı yedekleri 30 gün tutulur. Şifreler geri döndürülemez
            biçimde (özet olarak) saklanır; her kullanıcı yalnız görevinin gerektirdiği derslere erişir ve tüm not değişiklikleri işlem kaydına yazılır.
          </p>
        </section>

        <section>
          <h2 className="mb-1 font-semibold text-gray-900">Haklarınız</h2>
          <p>
            KVKK md. 11 uyarınca kişisel verilerinizin işlenip işlenmediğini öğrenme, bilgi talep etme, düzeltilmesini ya da silinmesini isteme ve
            itiraz etme haklarına sahipsiniz. Başvurularınızı üniversitenin KVKK başvuru kanalları üzerinden iletebilirsiniz.
          </p>
        </section>

        <Link to="/giris" className="inline-block text-sm font-semibold text-gray-600 hover:text-gray-900">
          ← Girişe dön
        </Link>
      </article>
    </div>
  )
}
