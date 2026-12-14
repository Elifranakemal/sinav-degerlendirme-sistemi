import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ChevronDown, ChevronUp } from "lucide-react";
import { useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import { api, seasonLabel, type Course, type Term, type TermSeason, type TermStatus } from "../../api";
import { useAuth } from "../../auth";
import { Alert, Button, Spinner, errorMessage, fmt } from "../../components/ui";
import { Box } from "./Box";

const status: Record<TermStatus, { label: string; hint: string; cls: string }> = {
  Open: { label: "Açık", hint: "Ders girişi ve not düzenleme sürüyor", cls: "bg-green-50 text-green-700 border-green-200" },
  Closed: { label: "Kapalı", hint: "Yalnız okunur, yeniden açılabilir", cls: "bg-amber-50 text-amber-700 border-amber-200" },
  Archived: { label: "Arşivde", hint: "Yalnız okunur; gerekçeyle arşivden çıkarılabilir", cls: "bg-gray-100 text-gray-600 border-gray-300" },
};

/** Güncel dönem: eylül-ocak güz, şubat-ağustos bahar (sunucudaki kuralla aynı). */
function currentTerm() {
  const n = new Date();
  const m = n.getMonth() + 1;
  return { year: m >= 9 ? `${n.getFullYear()}-${n.getFullYear() + 1}` : `${n.getFullYear() - 1}-${n.getFullYear()}`, season: m >= 9 || m === 1 ? "Fall" : "Spring" };
}

/** Önceki yılın aynı döneminden (güz-güz, bahar-bahar) farkı: ▲ yeşil artış, ▼ kırmızı düşüş. */
function Delta({ now, before }: { now: number | null; before: number | null | undefined }) {
  if (now === null || before === null || before === undefined) return null;
  const d = Math.round((now - before) * 10) / 10;
  if (d === 0) return <span className="ml-1 text-xs text-gray-400">=</span>;
  return <span className={`ml-1 text-xs ${d > 0 ? "text-green-600" : "text-red-600"}`}>{d > 0 ? "▲" : "▼"} {fmt(Math.abs(d))}</span>;
}

/**
 * Dönemler: dekanlık/admin dönemi kapatır, yeniden açar, arşivler. Güncel dönem üstte, geçmiş dönemler yıla göre gruplu, arşivdekiler katlı.
 * Her dönemin ortalaması ve başarı oranı yan yana durur, önceki yılın aynı dönemiyle fark gösterilir.
 */
export function TermsPanel() {
  const qc = useQueryClient();
  const isAdmin = useAuth().user?.role === "Admin";
  const [faculty, setFaculty] = useState<number | null>(null);
  const faculties = useQuery({ queryKey: ["admin-faculties"], queryFn: () => api.get<{ id: number; name: string }[]>("/admin/faculties"), enabled: isAdmin });
  const terms = useQuery({ queryKey: ["terms", faculty], queryFn: () => api.get<Term[]>(`/terms${faculty ? `?facultyId=${faculty}` : ""}`) });
  const [confirm, setConfirm] = useState<string | null>(null);
  const [unarchive, setUnarchive] = useState<{ key: string; reason: string } | null>(null);
  const [showArchive, setShowArchive] = useState(false);
  const [showChart, setShowChart] = useState(true);
  const [opened, setOpened] = useState<string | null>(null); // verileri gösterilen dönem
  const navigate = useNavigate();
  const cur0 = currentTerm();
  const [newTerm, setNewTerm] = useState<{ year: string; season: TermSeason; reason: string } | null>(null);
  const open = useMutation({
    mutationFn: (v: { year: string; season: TermSeason; reason: string }) => api.post<Term[]>("/terms", { academicYear: v.year, season: v.season, reason: v.reason, facultyId: faculty }),
    onSuccess: (data, v) => {
      qc.setQueryData(["terms", faculty], data);
      navigate(`/donem-kurulumu/${v.year}/${v.season}`);
    },
  });
  const set = useMutation({
    mutationFn: (v: { academicYear: string; season: Term["season"]; status: TermStatus; reason?: string }) => api.put<Term[]>("/terms", { ...v, facultyId: faculty }),
    onSuccess: (data) => {
      qc.setQueryData(["terms", faculty], data);
      qc.invalidateQueries({ queryKey: ["courses"] });
      qc.invalidateQueries({ queryKey: ["course"] });
      setConfirm(null);
      setUnarchive(null);
    },
  });

  const all = terms.data ?? [];
  const cur = currentTerm();
  const current = all.find((t) => t.academicYear === cur.year && t.season === cur.season);
  const archivedKeys = new Set(all.filter((t) => t.status === "Archived").map((t) => `${t.academicYear}-${t.season}`));
  // Yıl grupları: tüm dönemleri arşivde olan yıl "Arşiv" bölümüne gider; güncel dönem ayrıca üstte gösterilir.
  const years = [...new Set(all.map((t) => t.academicYear))];
  const yearArchived = (y: string) => all.filter((t) => t.academicYear === y).every((t) => archivedKeys.has(`${t.academicYear}-${t.season}`));
  const activeYears = years.filter((y) => !yearArchived(y));
  const archivedYears = years.filter(yearArchived);
  const before = (t: Term) => all.find((x) => x.season === t.season && x.academicYear === prevYear(t.academicYear));
  const chart = [...all].filter((t) => t.meanScore !== null).reverse().map((t) => ({ name: `${t.academicYear.slice(2, 4)}-${t.academicYear.slice(7)} ${seasonLabel[t.season]}`, Ortalama: t.meanScore, "Başarı %": t.passRate }));

  const actions = (t: Term) => {
    const key = `${t.academicYear}-${t.season}`;
    const go = (st: TermStatus, reason?: string) => set.mutate({ academicYear: t.academicYear, season: t.season, status: st, reason });
    return (
      <div className="flex flex-wrap justify-end gap-2">
        {t.status === "Open" && <Button variant="secondary" onClick={() => go("Closed")} loading={set.isPending}>Kapat</Button>}
        {t.status === "Closed" && <Button variant="secondary" onClick={() => go("Open")} loading={set.isPending}>Yeniden Aç</Button>}
        {t.status === "Closed" && confirm !== key && <Button variant="secondary" onClick={() => setConfirm(key)}>Arşivle</Button>}
        {t.status === "Archived" && unarchive?.key !== key && <Button variant="secondary" onClick={() => setUnarchive({ key, reason: "" })}>Arşivden Çıkar</Button>}
      </div>
    );
  };

  const termRow = (t: Term) => {
    const key = `${t.academicYear}-${t.season}`;
    const s = status[t.status];
    const prev = before(t);
    const go = (st: TermStatus, reason?: string) => set.mutate({ academicYear: t.academicYear, season: t.season, status: st, reason });
    return (
      <div key={key} className="border-t border-gray-100 py-3 first:border-t-0">
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2">
          <div className="w-28">
            <div className="font-semibold">{seasonLabel[t.season]}</div>
            <span className={`mt-1 inline-block rounded-full border px-2 py-0.5 text-xs ${s.cls}`} title={s.hint}>{s.label}</span>
          </div>
          <div className="grid min-w-0 flex-1 grid-cols-2 gap-3 text-sm sm:grid-cols-4">
            <div><div className="text-xs text-gray-500">Ders</div>{t.courseCount}</div>
            <div><div className="text-xs text-gray-500">Öğrenci</div>{t.students || "—"}</div>
            <div><div className="text-xs text-gray-500">Ortalama</div>{t.meanScore === null ? "—" : <>{fmt(t.meanScore)}<Delta now={t.meanScore} before={prev?.meanScore} /></>}</div>
            <div><div className="text-xs text-gray-500">Başarı oranı</div>{t.passRate === null ? "—" : <>%{fmt(t.passRate)}<Delta now={t.passRate} before={prev?.passRate} /></>}</div>
          </div>
          {actions(t)}
        </div>
        <button onClick={() => setOpened(opened === key ? null : key)} className="mt-1 text-xs font-semibold text-gray-700 underline hover:text-gray-900">
          {opened === key ? "Dönem verilerini gizle" : "Dönem verilerini göster"}
        </button>
        {opened === key && <TermCourses year={t.academicYear} season={t.season} />}
        {t.gradingSnapshot && (
          <details className="mt-1 text-xs text-gray-500">
            <summary className="cursor-pointer">Bu dönemde geçerli notlandırma kuralı</summary>
            <p className="mt-1">{t.gradingSnapshot}</p>
          </details>
        )}
        {confirm === key && (
          <div className="mt-2 rounded-lg border border-amber-300 bg-amber-50 p-3 text-xs text-amber-900">
            <b>{t.academicYear} {seasonLabel[t.season]}</b> arşivlenecek: {t.courseCount} dersin sınav ve notları salt okunur olur.
            {" Gerekirse gerekçe yazarak arşivden çıkarılabilir."}
            <div className="mt-2 flex justify-end gap-2">
              <Button variant="secondary" onClick={() => setConfirm(null)}>Vazgeç</Button>
              <Button variant="danger" onClick={() => go("Archived")} loading={set.isPending}>Evet, arşivle</Button>
            </div>
          </div>
        )}
        {unarchive?.key === key && (
          <div className="mt-2 rounded-lg border border-gray-300 bg-white p-3 text-xs">
            Dönem önce <b>kapalı</b> duruma döner; gerekirse sonra "Yeniden Aç". Gerekçe işlem kaydına yazılır.
            <textarea value={unarchive.reason} onChange={(e) => setUnarchive({ key, reason: e.target.value })} placeholder="Gerekçe (ör. yanlışlıkla arşivlendi)" rows={2} className="mt-2 w-full rounded-lg border border-gray-200 px-2 py-1 text-sm" />
            <div className="mt-2 flex justify-end gap-2">
              <Button variant="secondary" onClick={() => setUnarchive(null)}>Vazgeç</Button>
              <Button disabled={!unarchive.reason.trim()} onClick={() => go("Closed", unarchive.reason)} loading={set.isPending}>Arşivden Çıkar</Button>
            </div>
          </div>
        )}
      </div>
    );
  };

  const yearCard = (y: string) => (
    <div key={y} className="rounded-xl border border-gray-200 px-4 py-2">
      <h3 className="pt-2 text-sm font-semibold text-gray-700">{y} akademik yılı</h3>
      {all.filter((t) => t.academicYear === y).sort((a, b) => (a.season === "Fall" ? -1 : 1) - (b.season === "Fall" ? -1 : 1)).map(termRow)}
    </div>
  );

  return (
    <Box title="Dönemler ve Arşiv">
      <ul className="-mt-2 mb-4 space-y-1 text-sm text-gray-600">
        <li><b className="text-green-700">Açık</b> — ders girişi ve not düzenleme sürer.</li>
        <li><b className="text-amber-700">Kapalı</b> — dersler yalnız okunur; o günkü notlandırma kuralı dönemde dondurulur. Yeniden açılabilir.</li>
        <li><b className="text-gray-700">Arşivde</b> — yalnız okunur. Yalnız kapalı dönem arşivlenir; gerekçe yazarak arşivden çıkarılır. Dönemin verilerini görmek için "Dönem verilerini göster".</li>
      </ul>
      {newTerm ? (
        <div className="mb-4 rounded-xl border border-brand bg-brand-soft/40 p-4 text-sm">
          <div className="flex flex-wrap items-center gap-3 font-semibold">
            Yeni dönem:
            <input value={newTerm.year} onChange={(e) => setNewTerm({ ...newTerm, year: e.target.value })} placeholder="2027-2028" className="w-32 rounded-lg border border-gray-200 px-3 py-2 text-center font-normal" />
            <select value={newTerm.season} onChange={(e) => setNewTerm({ ...newTerm, season: e.target.value as TermSeason })} className="rounded-lg border border-gray-200 bg-white px-3 py-2 font-normal">
              <option value="Fall">Güz</option>
              <option value="Spring">Bahar</option>
            </select>
          </div>
          <textarea value={newTerm.reason} onChange={(e) => setNewTerm({ ...newTerm, reason: e.target.value })} placeholder="Gerekçe (ör. 2027-2028 güz yarıyılı akademik takvime göre başladı)" rows={2} className="mt-3 w-full rounded-lg border border-gray-200 px-3 py-2" />
          <p className="mt-1 text-xs text-gray-500">Açtıktan sonra sırayla optik form ve harf notu aralığı sayfalarına geçersiniz; geçmiş formatları seçebilirsiniz.</p>
          {open.isError && <Alert kind="error">{errorMessage(open.error)}</Alert>}
          <div className="mt-2 flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setNewTerm(null)}>Vazgeç</Button>
            <Button disabled={!newTerm.reason.trim()} onClick={() => open.mutate(newTerm)} loading={open.isPending}>Dönemi Aç ve Kur</Button>
          </div>
        </div>
      ) : (
        <div className="mb-4 flex justify-end">
          <Button onClick={() => setNewTerm(nextTerm(cur0))}>Yeni Dönem Aç</Button>
        </div>
      )}
      {isAdmin && (
        <label className="mb-4 flex items-center gap-3 text-sm font-semibold">
          Fakülte:
          <select value={faculty ?? ""} onChange={(e) => setFaculty(e.target.value ? Number(e.target.value) : null)} className="rounded-lg border border-gray-200 bg-white px-3 py-2 font-normal">
            <option value="">Tüm fakülteler</option>
            {faculties.data?.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
          </select>
        </label>
      )}
      {set.isError && <Alert kind="error">{errorMessage(set.error)}</Alert>}
      {!terms.data ? (
        <Spinner />
      ) : (
        <div className="space-y-5">
          {current && (
            <section className="rounded-xl border-2 border-brand bg-brand-soft/40 px-4 py-2">
              <h3 className="pt-2 text-sm font-semibold">Güncel dönem · {current.academicYear} {seasonLabel[current.season]}</h3>
              {termRow(current)}
            </section>
          )}

          {chart.length > 1 && (
            <section className="rounded-xl border border-gray-200">
              <button onClick={() => setShowChart(!showChart)} className="flex w-full items-center justify-between px-4 py-3 text-left text-sm font-semibold">
                Dönemleri karşılaştır
                {showChart ? <ChevronUp className="size-4" /> : <ChevronDown className="size-4" />}
              </button>
              {showChart && (
                <div className="h-64 px-2 pb-3">
                  <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={chart}>
                      <CartesianGrid strokeDasharray="3 3" vertical={false} />
                      <XAxis dataKey="name" tick={{ fontSize: 11 }} />
                      <YAxis domain={[0, 100]} tick={{ fontSize: 11 }} />
                      <Tooltip />
                      <Legend />
                      <Bar dataKey="Ortalama" fill="#6366f1" />
                      <Bar dataKey="Başarı %" fill="#10b981" />
                    </BarChart>
                  </ResponsiveContainer>
                </div>
              )}
            </section>
          )}

          <div className="space-y-3">
            <h3 className="text-sm font-semibold text-gray-700">Dönemler</h3>
            {activeYears.map(yearCard)}
          </div>

          {archivedYears.length > 0 && (
            <section className="rounded-xl border border-gray-200">
              <button onClick={() => setShowArchive(!showArchive)} className="flex w-full items-center justify-between px-4 py-3 text-left text-sm font-semibold">
                Arşiv ({archivedYears.length} akademik yıl)
                {showArchive ? <ChevronUp className="size-4" /> : <ChevronDown className="size-4" />}
              </button>
              {showArchive && <div className="space-y-3 px-4 pb-4">{archivedYears.map(yearCard)}</div>}
            </section>
          )}
        </div>
      )}
    </Box>
  );
}

/** Güncel dönemden sonraki dönem: güz → aynı yılın baharı, bahar → sonraki yılın güzü. */
function nextTerm(c: { year: string; season: string }) {
  if (c.season === "Fall") return { year: c.year, season: "Spring" as TermSeason, reason: "" };
  const [a, b] = c.year.split("-").map(Number);
  return { year: `${a + 1}-${b + 1}`, season: "Fall" as TermSeason, reason: "" };
}

/** Dönemin dersleri (arşivdekiler dahil, salt okunur): tıklayınca dersin sınav ve raporlarına gidilir. */
function TermCourses({ year, season }: { year: string; season: TermSeason }) {
  const list = useQuery({ queryKey: ["courses", "term", year], queryFn: () => api.get<Course[]>(`/courses?year=${year}`) });
  if (!list.data) return <Spinner />;
  const rows = list.data.filter((c) => c.season === season);
  if (rows.length === 0) return <p className="mt-2 text-xs text-gray-500">Bu dönemde ders yok.</p>;
  return (
    <table className="mt-2 w-full text-left text-sm">
      <thead className="text-xs text-gray-500">
        <tr><th className="py-1">Kod</th><th>Ders</th><th>Bölüm</th><th>Öğretim elemanı</th></tr>
      </thead>
      <tbody>
        {rows.map((c) => (
          <tr key={c.id} className="border-t border-gray-100">
            <td className="py-1">{c.code}</td>
            <td><Link to={`/dersler/${c.id}`} className="font-semibold hover:underline">{c.name}</Link></td>
            <td>{c.departmentName}</td>
            <td>{c.instructorName}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function prevYear(y: string) {
  const [a, b] = y.split("-").map(Number);
  return `${a - 1}-${b - 1}`;
}
