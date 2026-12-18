import { useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import type { UptimeBucket } from '../types';
import { formatClockTime, formatMs, formatPercent, formatShortDateTime } from '../lib/format';
import { ChartIcon } from './icons';

function useChartSize<T extends HTMLElement>() {
  const ref = useRef<T | null>(null);
  const [size, setSize] = useState({ width: 0, height: 0 });

  useEffect(() => {
    const element = ref.current;
    if (!element) return;
    const update = () => {
      const rect = element.getBoundingClientRect();
      const width = Math.max(1, Math.round(rect.width));
      const height = Math.max(1, Math.round(rect.height));
      setSize((previous) =>
        previous.width === width && previous.height === height ? previous : { width, height },
      );
    };
    update();
    const observer = new ResizeObserver(update);
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  return [ref, size] as const;
}

interface Props {
  series: UptimeBucket[];
  thresholdMs: number;
  hours: number;
}

export function LatencyChart({ series, thresholdMs, hours }: Props) {
  const [containerRef, size] = useChartSize<HTMLDivElement>();
  const [activeIndex, setActiveIndex] = useState<number | null>(null);

  const values = series.map((bucket) => bucket.avgLatencyMs);
  const dataValues = values.filter((value): value is number => value !== null);
  const hasData = dataValues.length > 0;
  const dataMax = hasData ? Math.max(...dataValues) : 0;
  const totalChecks = series.reduce((sum, bucket) => sum + bucket.checkCount, 0);

  const includeBaseline = hasData && thresholdMs > 0 && thresholdMs <= Math.max(dataMax, 1) * 1.5;
  const maxY = Math.max(100, dataMax * 1.25, includeBaseline ? thresholdMs * 1.1 : 0);

  const width = size.width || 0;
  const height = size.height || 208;
  const padX = 2;
  const padTop = 12;
  const padBottom = 10;

  const xFor = (index: number) =>
    series.length <= 1 ? width / 2 : padX + (index / (series.length - 1)) * (width - padX * 2);
  const yFor = (value: number) =>
    height - padBottom - (value / maxY) * (height - padTop - padBottom);

  // Consecutive runs of buckets that have latency data (gaps break the line).
  const runs: { index: number; value: number }[][] = [];
  let currentRun: { index: number; value: number }[] = [];
  series.forEach((bucket, index) => {
    if (bucket.avgLatencyMs === null) {
      if (currentRun.length > 0) {
        runs.push(currentRun);
        currentRun = [];
      }
    } else {
      currentRun.push({ index, value: bucket.avgLatencyMs });
    }
  });
  if (currentRun.length > 0) runs.push(currentRun);

  function handlePointer(event: ReactPointerEvent<HTMLDivElement>) {
    if (series.length === 0) return;
    const rect = event.currentTarget.getBoundingClientRect();
    if (rect.width <= 0) return;
    const ratio = (event.clientX - rect.left) / rect.width;
    const index = Math.max(0, Math.min(series.length - 1, Math.round(ratio * (series.length - 1))));
    setActiveIndex(index);
  }

  const activeBucket = activeIndex !== null ? series[activeIndex] ?? null : null;
  const activeValue = activeBucket?.avgLatencyMs ?? null;
  const activeX = activeIndex !== null && width > 0 ? xFor(activeIndex) : null;
  const activeY = activeValue !== null ? yFor(activeValue) : null;

  function rangeLabel(bucket: UptimeBucket): string {
    return hours > 24
      ? `${formatShortDateTime(bucket.startUtc)} – ${formatShortDateTime(bucket.endUtc)}`
      : `${formatClockTime(bucket.startUtc)} – ${formatClockTime(bucket.endUtc)} UTC`;
  }

  const tickIndices =
    series.length <= 5
      ? series.map((_, index) => index)
      : Array.from(
          new Set([
            0,
            Math.floor((series.length - 1) / 4),
            Math.floor((series.length - 1) / 2),
            Math.floor(((series.length - 1) * 3) / 4),
            series.length - 1,
          ]),
        );

  return (
    <section
      aria-label="Response time chart"
      className="rounded-card border border-hairline bg-card p-5 sm:p-6"
    >
      <div className="mb-5 flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h2 className="font-headline text-headline-sm text-ink">Response time ({hours}h)</h2>
          <p className="mt-0.5 font-body text-body-sm text-subtle tabular-nums">
            Baseline threshold: {thresholdMs} ms • {totalChecks} check{totalChecks === 1 ? '' : 's'}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-4 font-body text-body-sm text-subtle">
          <span className="flex items-center gap-1.5">
            <span className="inline-block h-[1.5px] w-3 bg-ink" aria-hidden="true" />
            Avg latency
          </span>
          {includeBaseline && (
            <span className="flex items-center gap-1.5">
              <span className="inline-block w-3 border-t border-dashed border-subtle" aria-hidden="true" />
              Baseline {thresholdMs} ms
            </span>
          )}
        </div>
      </div>

      {!hasData ? (
        <div className="flex h-48 flex-col items-center justify-center gap-2 rounded-card border border-hairline bg-surface px-4 text-center">
          <ChartIcon className="h-4 w-4 text-subtle" />
          <p className="font-body text-body-sm text-subtle">
            No successful checks recorded in the last {hours} hours.
          </p>
          <p className="font-body text-body-sm text-subtle">
            The chart will populate after checks complete.
          </p>
        </div>
      ) : (
        <>
          <div
            ref={containerRef}
            className="relative h-52 w-full touch-pan-y select-none sm:h-56"
            onPointerMove={handlePointer}
            onPointerDown={handlePointer}
            onPointerLeave={() => setActiveIndex(null)}
          >
            {width > 0 && (
              <svg
                className="absolute inset-0 h-full w-full"
                viewBox={`0 0 ${width} ${height}`}
                preserveAspectRatio="none"
                role="img"
                aria-label={`Average response time per interval over the last ${hours} hours, with ${dataValues.length} intervals of data.`}
              >
                {/* Horizontal grid lines */}
                {[0.25, 0.5, 0.75].map((fraction) => {
                  const y = padTop + (height - padTop - padBottom) * fraction;
                  return (
                    <line
                      key={fraction}
                      x1={0}
                      x2={width}
                      y1={y}
                      y2={y}
                      stroke="currentColor"
                      strokeWidth={1}
                      vectorEffect="non-scaling-stroke"
                      className="text-hairline"
                    />
                  );
                })}

                {/* Baseline (slow threshold) */}
                {includeBaseline && (
                  <line
                    x1={0}
                    x2={width}
                    y1={yFor(thresholdMs)}
                    y2={yFor(thresholdMs)}
                    stroke="currentColor"
                    strokeWidth={1}
                    strokeDasharray="4 4"
                    vectorEffect="non-scaling-stroke"
                    className="text-subtle"
                  />
                )}

                {/* Latency line segments */}
                {runs.map((run) =>
                  run.length > 1 ? (
                    <polyline
                      key={`run-${run[0].index}`}
                      fill="none"
                      stroke="currentColor"
                      strokeWidth={1.5}
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      vectorEffect="non-scaling-stroke"
                      className="text-ink"
                      points={run
                        .map((point) => `${xFor(point.index).toFixed(1)},${yFor(point.value).toFixed(1)}`)
                        .join(' ')}
                    />
                  ) : (
                    <circle
                      key={`dot-${run[0].index}`}
                      cx={xFor(run[0].index)}
                      cy={yFor(run[0].value)}
                      r={2.5}
                      fill="currentColor"
                      className="text-ink"
                    />
                  ),
                )}

                {/* Active hover guide */}
                {activeX !== null && (
                  <line
                    x1={activeX}
                    x2={activeX}
                    y1={padTop}
                    y2={height - padBottom}
                    stroke="currentColor"
                    strokeWidth={1}
                    vectorEffect="non-scaling-stroke"
                    className="text-hairline"
                  />
                )}
                {activeX !== null && activeY !== null && (
                  <circle cx={activeX} cy={activeY} r={3.5} fill="currentColor" className="text-ink" />
                )}
              </svg>
            )}

            {activeBucket && activeIndex !== null && (
              <div
                className="pointer-events-none absolute top-2 z-10 w-44 rounded-card border border-hairline bg-surface px-3 py-2"
                style={{
                  left: `clamp(5.5rem, ${((activeX ?? 0) / Math.max(width, 1)) * 100}%, calc(100% - 5.5rem))`,
                  transform: 'translateX(-50%)',
                }}
              >
                <div className="mb-1 font-label text-label-sm text-subtle tabular-nums">
                  {rangeLabel(activeBucket)}
                </div>
                {activeBucket.checkCount === 0 ? (
                  <div className="font-body text-body-sm text-subtle">No checks in this interval.</div>
                ) : (
                  <div className="grid grid-cols-2 gap-x-4 gap-y-0.5 font-body text-body-sm tabular-nums">
                    <span className="text-subtle">Uptime</span>
                    <span className="text-right text-ink">{formatPercent(activeBucket.uptimePercent)}</span>
                    <span className="text-subtle">Avg latency</span>
                    <span className="text-right text-ink">{formatMs(activeBucket.avgLatencyMs)}</span>
                    <span className="text-subtle">Checks</span>
                    <span className="text-right text-ink">{activeBucket.checkCount}</span>
                  </div>
                )}
              </div>
            )}
          </div>

          <div className="mt-2 flex justify-between gap-2 font-body text-label-sm text-subtle tabular-nums sm:text-body-sm">
            {tickIndices.map((index) => (
              <span key={index}>
                {index === series.length - 1
                  ? 'Now'
                  : hours > 24
                    ? formatShortDateTime(series[index].startUtc)
                    : formatClockTime(series[index].startUtc)}
              </span>
            ))}
          </div>
        </>
      )}
    </section>
  );
}
