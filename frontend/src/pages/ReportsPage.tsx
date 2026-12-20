import { ChartIcon, DownloadIcon } from '../components/icons';
import { StatusDot, buttonPrimary, buttonSecondary } from '../components/ui';
import type { MonitorStatus } from '../types';

const REPORT_PDF = '/reports/pulseguard-weekly-report.pdf';
const REPORT_PNG = '/reports/pulseguard-weekly-report.png';

const REPORT_PERIOD = '14 Dec 2026 – 20 Dec 2026';

const reportStats = [
  { label: 'Monitors', value: '3' },
  { label: 'Uptime', value: '66.3%' },
  { label: 'Avg response', value: '1724 ms' },
  { label: 'Total checks', value: '6,048' },
];

interface ReportMonitorRow {
  name: string;
  url: string;
  uptime: string;
  avgResponse: string;
  checks: string;
  failures: string;
  status: MonitorStatus;
}

const reportMonitors: ReportMonitorRow[] = [
  {
    name: 'Zoverex Production API',
    url: 'https://api.zoverex.com/health',
    uptime: '100.0%',
    avgResponse: '143 ms',
    checks: '2,016',
    failures: '0',
    status: 'Operational',
  },
  {
    name: 'Checkout API',
    url: 'https://checkout.pulseguard-demo.com/health',
    uptime: '0.0%',
    avgResponse: '—',
    checks: '2,016',
    failures: '2,016',
    status: 'Down',
  },
  {
    name: 'Media CDN',
    url: 'https://cdn.pulseguard-demo.com/health',
    uptime: '99.0%',
    avgResponse: '3322 ms',
    checks: '2,016',
    failures: '21',
    status: 'Degraded',
  },
];

export function ReportsPage() {
  return (
    <div className="flex min-h-full flex-col">
      <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
        <h1 className="font-headline text-headline-lg text-ink">Reports</h1>
        <p className="mt-1 max-w-2xl font-body text-body-sm text-subtle">
          Weekly uptime and response-time report across your monitored endpoints.
        </p>
      </header>

      <div className="mx-auto flex w-full max-w-5xl flex-col gap-6 p-4 sm:p-6 lg:p-8">
        <section aria-label="Report summary" className="grid grid-cols-2 gap-px overflow-hidden rounded-card border border-hairline bg-hairline sm:grid-cols-4">
          {reportStats.map((stat) => (
            <div key={stat.label} className="flex flex-col gap-1 bg-card p-4">
              <span className="font-body text-body-sm text-subtle">{stat.label}</span>
              <span className="font-metric text-metric-md text-ink tabular-nums">{stat.value}</span>
            </div>
          ))}
        </section>

        <section
          aria-labelledby="weekly-report-heading"
          className="flex flex-col gap-4 rounded-card border border-hairline bg-card p-5 sm:p-6"
        >
          <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
            <div className="flex items-start gap-3">
              <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-card border border-hairline bg-surface text-ink">
                <ChartIcon className="h-4 w-4" />
              </div>
              <div>
                <h2 id="weekly-report-heading" className="font-headline text-headline-sm text-ink">
                  Weekly Uptime Report
                </h2>
                <p className="mt-1 font-body text-body-sm text-subtle">
                  {REPORT_PERIOD} · All times UTC · PDF includes a per-monitor page for each endpoint.
                </p>
              </div>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2 border-t border-hairline pt-4">
            <a
              href={REPORT_PDF}
              download="PulseGuard-Weekly-Report.pdf"
              className={buttonPrimary}
            >
              <DownloadIcon className="h-4 w-4" />
              <span>Download PDF</span>
            </a>
            <a
              href={REPORT_PNG}
              download="PulseGuard-Weekly-Report.png"
              className={buttonSecondary}
            >
              <DownloadIcon className="h-4 w-4" />
              <span>Download PNG</span>
            </a>
          </div>
        </section>

        <section aria-labelledby="report-monitors-heading" className="flex flex-col gap-3">
          <h2 id="report-monitors-heading" className="font-headline text-headline-sm text-ink">
            Monitors in this report
          </h2>
          <div className="overflow-x-auto rounded-card border border-hairline bg-card">
            <table className="w-full min-w-[620px] border-collapse text-left">
              <thead>
                <tr className="border-b border-hairline font-label text-label-sm text-subtle">
                  <th scope="col" className="px-4 py-3 font-label sm:px-5">Monitor</th>
                  <th scope="col" className="px-4 py-3 text-right font-label">Uptime</th>
                  <th scope="col" className="px-4 py-3 text-right font-label">Avg</th>
                  <th scope="col" className="px-4 py-3 text-right font-label">Checks</th>
                  <th scope="col" className="px-4 py-3 text-right font-label">Failures</th>
                  <th scope="col" className="px-4 py-3 pr-5 text-right font-label">Status</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-hairline">
                {reportMonitors.map((monitor) => (
                  <tr key={monitor.name}>
                    <td className="px-4 py-3.5 sm:px-5">
                      <div className="font-label text-label-md text-ink">{monitor.name}</div>
                      <div className="mt-0.5 break-all font-body text-body-sm text-subtle">
                        {monitor.url}
                      </div>
                    </td>
                    <td className="px-4 py-3.5 text-right font-metric text-metric-sm text-ink tabular-nums">
                      {monitor.uptime}
                    </td>
                    <td className="px-4 py-3.5 text-right font-metric text-metric-sm text-ink tabular-nums">
                      {monitor.avgResponse}
                    </td>
                    <td className="px-4 py-3.5 text-right font-metric text-metric-sm text-ink tabular-nums">
                      {monitor.checks}
                    </td>
                    <td className="px-4 py-3.5 text-right font-metric text-metric-sm text-ink tabular-nums">
                      {monitor.failures}
                    </td>
                    <td className="px-4 py-3.5 pr-5 text-right">
                      <span className="inline-flex items-center gap-1.5 font-label text-label-sm text-ink">
                        <StatusDot status={monitor.status} />
                        {monitor.status}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>

        <section aria-labelledby="report-preview-heading" className="flex flex-col gap-3">
          <div className="flex items-center justify-between gap-3">
            <h2 id="report-preview-heading" className="font-headline text-headline-sm text-ink">
              Report preview
            </h2>
            <a
              href={REPORT_PNG}
              target="_blank"
              rel="noreferrer"
              className="font-label text-label-sm text-ink underline underline-offset-2 focus-ring"
            >
              Open full size
            </a>
          </div>
          <div className="overflow-hidden rounded-card border border-hairline bg-white p-1 sm:p-2">
            <img
              src={REPORT_PNG}
              alt="PulseGuard weekly uptime report preview showing daily uptime bars, response-time chart and monitor table"
              className="h-auto w-full rounded-[2px]"
              loading="lazy"
            />
          </div>
        </section>
      </div>
    </div>
  );
}
