import { historySeries } from './product-data.js';

let chartPromise;
export function loadChart() {
  if (chartPromise) return chartPromise;
  chartPromise = new Promise((resolve, reject) => {
    const script = document.createElement('script');
    script.src = 'https://cdn.jsdelivr.net/npm/chart.js@4.5.1/dist/chart.umd.min.js';
    script.integrity = 'sha384-jb8JQMbMoBUzgWatfe6COACi2ljcDdZQ2OxczGA3bGNeWe+6DChMTBJemed7ZnvJ';
    script.crossOrigin = 'anonymous';
    let done = false;
    const finish = error => {
      if (done) return;
      done = true; clearTimeout(timer);
      if (error) { script.remove(); reject(error); } else resolve(window.Chart);
    };
    script.onload = () => finish(window.Chart ? null : new Error('Chart.js'));
    script.onerror = () => finish(new Error('Chart.js'));
    const timer = setTimeout(() => finish(new Error('Chart.js timeout')), 10000);
    document.head.append(script);
  }).catch(error => { chartPromise = null; throw error; });
  return chartPromise;
}

export function chartConfig(data) {
  const s = historySeries(data);
  const datasets = [
    { label: 'Редовна цена (€)', data: s.retail, borderColor: '#146daf', backgroundColor: '#146daf', pointRadius: 2 },
    { label: 'Промоционална цена (€)', data: s.promo, borderColor: '#17613e', backgroundColor: '#17613e', pointRadius: 3 },
  ];
  if (data.p30 != null) datasets.push({ label: 'P30 (€)', data: s.p30, borderColor: '#916918',
    backgroundColor: '#916918', borderDash: [6, 4], pointRadius: 0 });
  if (s.anomalies.some(v => v !== null)) datasets.push({ label: 'Необичаен скок', data: s.anomalies,
    borderColor: '#a72c2c', backgroundColor: '#a72c2c', pointRadius: 6, pointStyle: 'triangle', showLine: false });
  // Оцветяване само в границите на върнатите от API периоди.
  const bands = {
    id: 'inflatedPeriods',
    beforeDatasetsDraw(chart) {
      const { ctx, chartArea: area, scales: { x } } = chart;
      if (!area || !s.bands.length) return;
      const step = s.labels.length > 1 ? Math.abs(x.getPixelForValue(1) - x.getPixelForValue(0)) : area.width;
      ctx.save();
      ctx.fillStyle = 'rgba(194,90,35,0.17)';
      for (const band of s.bands) {
        const left = Math.max(area.left, x.getPixelForValue(band.from) - step / 2);
        const right = Math.min(area.right, x.getPixelForValue(band.to) + step / 2);
        ctx.fillRect(left, area.top, right - left, area.bottom - area.top);
      }
      ctx.restore();
    },
  };
  return { type: 'line', data: { labels: s.labels, datasets }, plugins: [bands],
    options: { responsive: true, maintainAspectRatio: false, locale: 'bg-BG', spanGaps: false,
      interaction: { intersect: false, mode: 'index' },
      scales: { x: { ticks: { maxTicksLimit: 8 } }, y: { title: { display: true, text: 'Цена (€)' } } } } };
}

export async function showPriceChart(container, canvas, status, data, signal) {
  if (!data.points?.length) { container.hidden = true; return; }
  let chart;
  signal?.addEventListener('abort', () => chart?.destroy(), { once: true });
  status.textContent = 'Зареждане на графиката…';
  try {
    const Chart = await loadChart();
    if (signal?.aborted) return;
    chart = new Chart(canvas, chartConfig(data));
    status.textContent = data.inflatedPeriods?.length ? 'Оранжев фон: периоди на повишение преди промоцията.' : '';
  } catch {
    if (!signal?.aborted) {
      container.hidden = true;
      status.textContent = 'Графиката не е достъпна. Всички наблюдавани цени са в таблицата.';
    }
  }
}
