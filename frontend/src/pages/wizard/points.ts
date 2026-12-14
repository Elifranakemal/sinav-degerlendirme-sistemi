/** Toplamı sorulara eşit dağıtır; kuruş artığı son soruya (backend Scoring.DistributePoints ile aynı). */
export function distribute(max: number, n: number) {
  if (n <= 0) return []
  const each = Math.floor((max / n) * 100) / 100
  const pts = Array(n).fill(each)
  pts[n - 1] = Math.round((max - each * (n - 1)) * 100) / 100
  return pts
}
