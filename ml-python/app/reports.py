"""Weekly uptime and response-time reports rendered with Matplotlib (Task 8).

The backend sends a compact, user-scoped weekly rollup (monitor totals + one row per UTC day) and
the service renders it as:

- **PDF:** a summary page (overall metrics, aggregate daily uptime bars, aggregate daily average
  response-time line, monitor table) followed by one page per monitor with its own daily charts.
- **PNG:** the summary page as a single image (monochrome, print-friendly).

Rendering uses explicit ``Figure`` objects (no pyplot global state) so requests can render in
FastAPI's thread pool without sharing figure state.
"""

from __future__ import annotations

import io
from datetime import date, datetime, timedelta, timezone

import matplotlib
import numpy as np
import pandas as pd
from matplotlib.backends.backend_agg import FigureCanvasAgg
from matplotlib.backends.backend_pdf import PdfPages
from matplotlib.figure import Figure
from matplotlib.lines import Line2D

from .schemas import ReportDaily, ReportMonitor, WeeklyReportRequest

# Monochrome palette matching the PulseGuard design system (black/white, hairline greys).
INK = "#18181B"
MUTED = "#71717A"
GRID = "#E4E4E7"
AXIS = "#D4D4D8"

matplotlib.rcParams.update(
    {
        "font.family": "DejaVu Sans",
        "text.color": INK,
        "figure.facecolor": "#FFFFFF",
        "savefig.facecolor": "#FFFFFF",
    }
)

PAGE_WIDTH = 8.27  # A4 portrait, inches
PAGE_HEIGHT = 11.69
PNG_DPI = 150
MAX_TABLE_ROWS = 10


def render_weekly_report(request: WeeklyReportRequest) -> bytes:
    """Renders the weekly report in the requested format ("pdf" or "png")."""
    if request.report_format == "png":
        return _render_png(request)
    return _render_pdf(request)


# ---------------------------------------------------------------------------
# Data helpers
# ---------------------------------------------------------------------------


def _utc(value: datetime) -> datetime:
    if value.tzinfo is None:
        return value.replace(tzinfo=timezone.utc)
    return value.astimezone(timezone.utc)


def _week_dates(request: WeeklyReportRequest) -> list[date]:
    start = _utc(request.week_start).date()
    end = _utc(request.week_end).date()
    span = max(0, min((end - start).days, 30))
    return [start + timedelta(days=offset) for offset in range(span + 1)]


def _week_label(request: WeeklyReportRequest) -> str:
    start = _utc(request.week_start)
    end = _utc(request.week_end)
    return f"{start:%d %b %Y} – {end:%d %b %Y}"


def _daily_arrays(
    daily: list[ReportDaily], dates: list[date]
) -> tuple[list[int], list[float | None], list[float | None]]:
    by_date = {entry.date: entry for entry in daily}
    checks: list[int] = []
    uptime: list[float | None] = []
    latency: list[float | None] = []
    for day in dates:
        entry = by_date.get(day.isoformat())
        if entry is None:
            checks.append(0)
            uptime.append(None)
            latency.append(None)
        else:
            checks.append(entry.check_count)
            uptime.append(entry.uptime_percent)
            latency.append(entry.avg_latency_ms)
    return checks, uptime, latency


def _aggregate_daily(
    request: WeeklyReportRequest, dates: list[date]
) -> tuple[list[int], list[float | None], list[float | None]]:
    """Aggregates monitors per UTC day with Pandas (sums checks/successes, weighted latency)."""
    rows: list[dict[str, object]] = []
    for monitor in request.monitors:
        for entry in monitor.daily:
            has_latency = entry.avg_latency_ms is not None and entry.success_count > 0
            rows.append(
                {
                    "date": entry.date,
                    "checks": int(entry.check_count),
                    "successes": int(entry.success_count),
                    "latency_sum": float(entry.avg_latency_ms) * int(entry.success_count)
                    if has_latency
                    else 0.0,
                    "latency_weight": int(entry.success_count) if has_latency else 0,
                }
            )

    if not rows:
        return [0 for _ in dates], [None for _ in dates], [None for _ in dates]

    frame = pd.DataFrame(rows)
    grouped = frame.groupby("date", as_index=False).agg(
        checks=("checks", "sum"),
        successes=("successes", "sum"),
        latency_sum=("latency_sum", "sum"),
        latency_weight=("latency_weight", "sum"),
    )
    indexed = grouped.set_index("date")

    checks_out: list[int] = []
    uptime_out: list[float | None] = []
    latency_out: list[float | None] = []

    for day in dates:
        key = day.isoformat()
        if key not in indexed.index:
            checks_out.append(0)
            uptime_out.append(None)
            latency_out.append(None)
            continue

        row = indexed.loc[key]
        checks = int(row["checks"])
        successes = int(row["successes"])
        weight = int(row["latency_weight"])
        checks_out.append(checks)
        uptime_out.append(round(successes * 100.0 / checks, 2) if checks > 0 else None)
        latency_out.append(round(float(row["latency_sum"]) / weight, 1) if weight > 0 else None)

    return checks_out, uptime_out, latency_out


def _overall_metrics(
    monitors: list[ReportMonitor],
) -> tuple[int, float | None, float | None, int]:
    total_checks = sum(monitor.check_count for monitor in monitors)
    total_success = sum(monitor.success_count for monitor in monitors)
    uptime = round(total_success * 100.0 / total_checks, 2) if total_checks > 0 else None

    weighted = [
        monitor
        for monitor in monitors
        if monitor.avg_latency_ms is not None and monitor.success_count > 0
    ]
    weight = sum(monitor.success_count for monitor in weighted)
    latency = (
        round(
            sum(float(monitor.avg_latency_ms) * monitor.success_count for monitor in weighted)
            / weight,
            1,
        )
        if weight > 0
        else None
    )
    return len(monitors), uptime, latency, total_checks


# ---------------------------------------------------------------------------
# Figure building blocks
# ---------------------------------------------------------------------------


def _new_figure() -> Figure:
    return Figure(figsize=(PAGE_WIDTH, PAGE_HEIGHT), dpi=PNG_DPI, facecolor="#FFFFFF")


def _hairline(fig: Figure, y: float, x0: float = 0.07, x1: float = 0.93) -> None:
    fig.add_artist(
        Line2D([x0, x1], [y, y], transform=fig.transFigure, color=GRID, linewidth=0.9)
    )


def _fmt_pct(value: float | None) -> str:
    return "—" if value is None else f"{value:.1f}%"


def _fmt_ms(value: float | None) -> str:
    return "—" if value is None else f"{value:.0f} ms"


def _shorten(text: str, limit: int) -> str:
    cleaned = " ".join(text.split())
    if len(cleaned) <= limit:
        return cleaned
    return cleaned[: max(1, limit - 1)] + "…"


def _draw_stats(fig: Figure, stats: list[tuple[str, str]]) -> None:
    x_positions = [0.07, 0.29, 0.51, 0.73]
    for index, (label, value) in enumerate(stats[:4]):
        x = x_positions[index]
        fig.text(x, 0.848, label.upper(), fontsize=7, color=MUTED, va="center")
        fig.text(x, 0.812, value, fontsize=17, fontweight="bold", color=INK, va="center")
        if index > 0:
            fig.add_artist(
                Line2D(
                    [x - 0.025, x - 0.025],
                    [0.795, 0.862],
                    transform=fig.transFigure,
                    color=GRID,
                    linewidth=0.8,
                )
            )


def _configure_axes(ax) -> None:
    ax.set_facecolor("#FFFFFF")
    for spine in ("top", "right", "left"):
        ax.spines[spine].set_visible(False)
    ax.spines["bottom"].set_color(AXIS)
    ax.spines["bottom"].set_linewidth(0.8)
    ax.tick_params(axis="both", colors="#52525B", labelsize=7.5, length=0)
    ax.grid(axis="y", color=GRID, linewidth=0.6)
    ax.set_axisbelow(True)


def _empty_chart(ax, message: str) -> None:
    for spine in ax.spines.values():
        spine.set_visible(False)
    ax.grid(False)
    ax.set_xticks([])
    ax.set_yticks([])
    ax.text(
        0.5,
        0.5,
        message,
        ha="center",
        va="center",
        fontsize=9,
        color=MUTED,
        transform=ax.transAxes,
    )


def _draw_uptime_chart(ax, dates: list[date], uptime_values: list[float | None]) -> None:
    if not any(value is not None for value in uptime_values):
        _empty_chart(ax, "No checks recorded in this period.")
        return

    _configure_axes(ax)
    positions = np.arange(len(dates))
    shown = [value is not None for value in uptime_values]
    heights = [float(value) if value is not None else 0.0 for value in uptime_values]

    ax.bar(
        positions[shown],
        np.asarray(heights)[shown],
        width=0.55,
        color=INK,
        edgecolor="none",
        zorder=2,
    )
    for index, value in enumerate(uptime_values):
        if value is not None:
            ax.text(
                index,
                min(value, 100.0) + 2,
                f"{value:.0f}%",
                ha="center",
                va="bottom",
                fontsize=7,
                color=INK,
            )

    ax.set_xlim(-0.6, len(dates) - 0.4)
    ax.set_ylim(0, 114)
    ax.set_yticks([0, 50, 100], labels=["0%", "50%", "100%"])
    ax.set_xticks(positions, [day.strftime("%a\n%d %b") for day in dates])


def _draw_latency_chart(ax, dates: list[date], latency_values: list[float | None]) -> None:
    if not any(value is not None for value in latency_values):
        _empty_chart(ax, "No response times recorded in this period.")
        return

    _configure_axes(ax)
    positions = np.arange(len(dates))
    values = [float("nan") if value is None else float(value) for value in latency_values]

    ax.plot(
        positions,
        values,
        color=INK,
        linewidth=1.8,
        marker="o",
        markersize=4.5,
        markerfacecolor="#FFFFFF",
        markeredgecolor=INK,
        markeredgewidth=1.4,
        zorder=3,
    )
    for index, value in enumerate(latency_values):
        if value is not None:
            ax.annotate(
                f"{value:.0f}",
                (index, value),
                textcoords="offset points",
                xytext=(0, 7),
                ha="center",
                fontsize=7,
                color=INK,
            )

    top = max(10.0, max((value for value in latency_values if value is not None), default=0.0) * 1.25)
    ax.set_xlim(-0.6, len(dates) - 0.4)
    ax.set_ylim(0, top)
    ax.set_xticks(positions, [day.strftime("%a\n%d %b") for day in dates])


def _draw_footer(fig: Figure, request: WeeklyReportRequest, right_note: str | None = None) -> None:
    _hairline(fig, 0.042)
    generated = _utc(request.generated_at).strftime("%d %b %Y %H:%M UTC")
    fig.text(
        0.07,
        0.024,
        f"PulseGuard · Weekly report · Generated {generated}",
        fontsize=7,
        color=MUTED,
        va="center",
    )
    if right_note:
        fig.text(0.93, 0.024, right_note, fontsize=7, color=MUTED, ha="right", va="center")


def _draw_monitor_table(fig: Figure, monitors: list[ReportMonitor]) -> None:
    fig.text(0.07, 0.285, "Monitors", fontsize=10.5, fontweight="bold", color=INK, va="center")

    columns = [
        (0.07, "MONITOR", "left"),
        (0.335, "URL", "left"),
        (0.695, "UPTIME", "right"),
        (0.785, "AVG", "right"),
        (0.87, "CHECKS", "right"),
        (0.93, "FAILURES", "right"),
    ]
    for x, label, align in columns:
        fig.text(
            x,
            0.261,
            label,
            fontsize=6.8,
            color=MUTED,
            ha=align,
            va="center",
            fontweight="bold",
        )
    _hairline(fig, 0.250)

    if not monitors:
        fig.text(
            0.5,
            0.195,
            "No monitors yet — add a monitor to start collecting uptime data.",
            ha="center",
            va="center",
            fontsize=9,
            color=MUTED,
        )
        return

    shown = monitors[:MAX_TABLE_ROWS]
    y = 0.230
    for monitor in shown:
        fig.text(0.07, y, _shorten(monitor.name, 28), fontsize=8, color=INK, va="center")
        fig.text(0.335, y, _shorten(monitor.url, 34), fontsize=7.2, color=MUTED, va="center")
        fig.text(
            0.695, y, _fmt_pct(monitor.uptime_percent), fontsize=7.8, color=INK, ha="right", va="center"
        )
        fig.text(
            0.785, y, _fmt_ms(monitor.avg_latency_ms), fontsize=7.8, color=INK, ha="right", va="center"
        )
        fig.text(
            0.87, y, f"{monitor.check_count:,}", fontsize=7.8, color=INK, ha="right", va="center"
        )
        fig.text(
            0.93, y, f"{monitor.failure_count:,}", fontsize=7.8, color=INK, ha="right", va="center"
        )
        y -= 0.017

    remaining = len(monitors) - len(shown)
    if remaining > 0:
        fig.text(
            0.07,
            y - 0.006,
            f"+ {remaining} more monitor(s) — per-monitor charts continue on later PDF pages.",
            fontsize=7.2,
            color=MUTED,
            va="center",
        )


# ---------------------------------------------------------------------------
# Pages
# ---------------------------------------------------------------------------


def _build_summary_figure(request: WeeklyReportRequest) -> Figure:
    fig = _new_figure()
    dates = _week_dates(request)
    monitors = request.monitors
    monitor_count, uptime, latency, total_checks = _overall_metrics(monitors)

    fig.text(0.07, 0.957, "PulseGuard", fontsize=10.5, fontweight="bold", color=INK, va="center")
    fig.text(
        0.93,
        0.957,
        "WEEKLY REPORT",
        fontsize=8,
        color=MUTED,
        ha="right",
        va="center",
    )
    fig.text(0.07, 0.918, "Weekly Uptime Report", fontsize=22, fontweight="bold", color=INK, va="center")
    fig.text(
        0.07,
        0.893,
        f"{_week_label(request)} · All times UTC",
        fontsize=9.5,
        color=MUTED,
        va="center",
    )
    fig.text(
        0.93,
        0.893,
        f"Generated {_utc(request.generated_at):%d %b %Y %H:%M} UTC",
        fontsize=8,
        color=MUTED,
        ha="right",
        va="center",
    )
    _hairline(fig, 0.876)

    _draw_stats(
        fig,
        [
            ("Monitors", f"{monitor_count:,}"),
            ("Uptime", "—" if uptime is None else f"{uptime:.1f}%"),
            ("Avg response", _fmt_ms(latency)),
            ("Total checks", f"{total_checks:,}"),
        ],
    )

    _, aggregate_uptime, aggregate_latency = _aggregate_daily(request, dates)

    fig.text(0.07, 0.762, "Daily uptime", fontsize=10, fontweight="bold", color=INK, va="center")
    uptime_ax = fig.add_axes((0.075, 0.585, 0.855, 0.158))
    _draw_uptime_chart(uptime_ax, dates, aggregate_uptime)

    fig.text(
        0.07,
        0.532,
        "Daily average response time (ms)",
        fontsize=10,
        fontweight="bold",
        color=INK,
        va="center",
    )
    latency_ax = fig.add_axes((0.075, 0.355, 0.855, 0.158))
    _draw_latency_chart(latency_ax, dates, aggregate_latency)

    _hairline(fig, 0.312)
    _draw_monitor_table(fig, monitors)
    _draw_footer(fig, request, "Summary · chart values are aggregated across all monitors")
    return fig


def _build_monitor_figure(request: WeeklyReportRequest, monitor: ReportMonitor) -> Figure:
    fig = _new_figure()
    dates = _week_dates(request)
    _, uptime_values, latency_values = _daily_arrays(monitor.daily, dates)

    fig.text(0.07, 0.957, "PulseGuard", fontsize=10.5, fontweight="bold", color=INK, va="center")
    fig.text(0.93, 0.957, "WEEKLY REPORT", fontsize=8, color=MUTED, ha="right", va="center")
    fig.text(0.07, 0.912, _shorten(monitor.name, 58), fontsize=18, fontweight="bold", color=INK, va="center")
    fig.text(0.07, 0.888, _shorten(monitor.url, 105), fontsize=8.5, color=MUTED, va="center")
    fig.text(
        0.93,
        0.888,
        f"{_week_label(request)} · UTC",
        fontsize=8,
        color=MUTED,
        ha="right",
        va="center",
    )
    _hairline(fig, 0.872)

    _draw_stats(
        fig,
        [
            ("Uptime", _fmt_pct(monitor.uptime_percent)),
            ("Avg response", _fmt_ms(monitor.avg_latency_ms)),
            ("Checks", f"{monitor.check_count:,}"),
            ("Failures", f"{monitor.failure_count:,}"),
        ],
    )

    fig.text(0.07, 0.752, "Daily uptime", fontsize=10, fontweight="bold", color=INK, va="center")
    uptime_ax = fig.add_axes((0.085, 0.555, 0.835, 0.172))
    _draw_uptime_chart(uptime_ax, dates, uptime_values)

    fig.text(
        0.07,
        0.492,
        "Daily average response time (ms)",
        fontsize=10,
        fontweight="bold",
        color=INK,
        va="center",
    )
    latency_ax = fig.add_axes((0.085, 0.295, 0.835, 0.172))
    _draw_latency_chart(latency_ax, dates, latency_values)

    _hairline(fig, 0.140)
    fig.text(
        0.07,
        0.112,
        f"Monitor ID {monitor.id}",
        fontsize=7.2,
        color=MUTED,
        va="center",
    )
    fig.text(
        0.07,
        0.065,
        f"PulseGuard · Weekly report · Generated {_utc(request.generated_at):%d %b %Y %H:%M} UTC",
        fontsize=7,
        color=MUTED,
        va="center",
    )
    fig.text(
        0.93,
        0.065,
        "Response times average successful checks only",
        fontsize=7,
        color=MUTED,
        ha="right",
        va="center",
    )
    return fig


# ---------------------------------------------------------------------------
# Format encoders
# ---------------------------------------------------------------------------


def _render_png(request: WeeklyReportRequest) -> bytes:
    fig = _build_summary_figure(request)
    FigureCanvasAgg(fig)
    buffer = io.BytesIO()
    fig.savefig(buffer, format="png", dpi=PNG_DPI, facecolor="#FFFFFF")
    fig.clear()
    return buffer.getvalue()


def _render_pdf(request: WeeklyReportRequest) -> bytes:
    buffer = io.BytesIO()
    with PdfPages(buffer) as pdf:
        summary = _build_summary_figure(request)
        pdf.savefig(summary, facecolor="#FFFFFF")
        summary.clear()

        for monitor in request.monitors:
            page = _build_monitor_figure(request, monitor)
            pdf.savefig(page, facecolor="#FFFFFF")
            page.clear()

    return buffer.getvalue()
