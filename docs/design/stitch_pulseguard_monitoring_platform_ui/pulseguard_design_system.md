---
name: "PulseGuard — Enterprise Observability"
description: "High-craft, monochrome-first design system for PulseGuard, an uptime and API performance monitoring platform inspired by Linear, Vercel, and Stripe."
---

## Overview

PulseGuard is an enterprise-grade uptime and API performance monitoring platform built for engineering teams who value precision, speed, and zero visual noise. The aesthetic is **Minimalist Technical Precision**: crisp monochrome surfaces, razor-sharp 1px hairline borders, generous whitespace, and strict typographic hierarchy. Color is reserved exclusively for tiny 6px status dots and uptime bars—never decorative badges, pills, or gradients.

## Colors

The system operates natively in both **Crisp Light Mode** (Pure White `#FFFFFF` canvas, `#FAFAFA` cards, `#E4E4E7` hairline borders, `#09090B` near-black text) and **Pure Black Dark Mode** (True Black `#09090B` canvas, elevated `#121215` cards, `#27272A` hairline borders, `#FAFAFA` white text).

- **Primary Actions:** High-contrast inverted monochrome (`#09090B` with `#FFFFFF` text in Light Mode; `#FAFAFA` with `#09090B` text in Dark Mode).
- **Status Indicators:** 6px solid dots and 2px uptime bars only—Emerald `#10B981` (Operational), Amber `#F59E0B` (Degraded/Warning), Crimson `#EF4444` (Down)—always paired with plain muted text.
- **No Badges, No Pills, No Glows:** Status is never wrapped in colored pill backgrounds or neon effects.

```yaml
colors:
  status-operational: "#10B981"
  status-degraded: "#F59E0B"
  status-down: "#EF4444"
  light:
    primary: "#09090B"
    on-primary: "#FFFFFF"
    surface: "#FFFFFF"
    on-surface: "#09090B"
    surface-card: "#FAFAFA"
    on-surface-card: "#09090B"
    surface-muted: "#F4F4F5"
    on-surface-muted: "#52525B"
    border: "#E4E4E7"
    text-muted: "#71717A"
  dark:
    primary: "#FAFAFA"
    on-primary: "#09090B"
    surface: "#09090B"
    on-surface: "#FAFAFA"
    surface-card: "#121215"
    on-surface-card: "#FAFAFA"
    surface-muted: "#18181B"
    on-surface-muted: "#A1A1AA"
    border: "#27272A"
    text-muted: "#A1A1AA"
```

## Typography

**Inter** is used exclusively across all screens, headings, body copy, and data tables. Headings enforce tight letter-spacing (`-0.02em`) for editorial authority, while all latency metrics (`ms`), timestamps, and uptime percentages use `tabular-nums` (`font-variant-numeric: tabular-nums`) for vertical alignment.

Icons use inline monochrome `<svg>` elements with a uniform `1.5px` stroke width (`stroke-width="1.5"`). Do not load or use Material Symbols or decorative emoji.

```yaml
typography:
  display-lg:
    fontFamily: "Inter"
    fontSize: 48px
    fontWeight: 600
    lineHeight: 54px
    letterSpacing: -0.02em
  display-lg-mobile:
    fontFamily: "Inter"
    fontSize: 32px
    fontWeight: 600
    lineHeight: 38px
    letterSpacing: -0.02em
  headline-lg:
    fontFamily: "Inter"
    fontSize: 24px
    fontWeight: 600
    lineHeight: 32px
    letterSpacing: -0.02em
  headline-md:
    fontFamily: "Inter"
    fontSize: 18px
    fontWeight: 600
    lineHeight: 26px
    letterSpacing: -0.02em
  headline-sm:
    fontFamily: "Inter"
    fontSize: 15px
    fontWeight: 600
    lineHeight: 22px
    letterSpacing: -0.01em
  body-lg:
    fontFamily: "Inter"
    fontSize: 16px
    fontWeight: 400
    lineHeight: 24px
    letterSpacing: -0.01em
  body-md:
    fontFamily: "Inter"
    fontSize: 14px
    fontWeight: 400
    lineHeight: 20px
    letterSpacing: 0px
  body-sm:
    fontFamily: "Inter"
    fontSize: 13px
    fontWeight: 400
    lineHeight: 18px
    letterSpacing: 0px
  label-lg:
    fontFamily: "Inter"
    fontSize: 14px
    fontWeight: 500
    lineHeight: 20px
    letterSpacing: 0px
  label-md:
    fontFamily: "Inter"
    fontSize: 13px
    fontWeight: 500
    lineHeight: 18px
    letterSpacing: 0px
  label-sm:
    fontFamily: "Inter"
    fontSize: 12px
    fontWeight: 500
    lineHeight: 16px
    letterSpacing: 0px
  metric-lg:
    fontFamily: "Inter"
    fontSize: 28px
    fontWeight: 600
    lineHeight: 34px
    letterSpacing: -0.02em
  metric-md:
    fontFamily: "Inter"
    fontSize: 18px
    fontWeight: 600
    lineHeight: 24px
    letterSpacing: -0.01em
  metric-sm:
    fontFamily: "Inter"
    fontSize: 13px
    fontWeight: 500
    lineHeight: 18px
    letterSpacing: 0px
```

## Layout & Spacing

Desktop applications use a slim 220px left navigation rail paired with a fluid main workspace (`max-w-7xl` where appropriate) and optional right overview panel (`280px`). Public Status Pages use a centered single-column layout (`760px` max-width) with generous vertical breathing room. A strict 4px/8px grid governs all padding, gaps, and alignments.

```yaml
spacing:
  gutter-xs: 4px
  gutter-sm: 8px
  gutter-md: 16px
  gutter-lg: 24px
  gutter-xl: 32px
  section: 48px
  page-margin: 32px
```

## Elevation & Depth

PulseGuard uses **Flat Hairline Surfaces** with zero heavy drop shadows. Hierarchy is established solely through subtle surface stepping (`#FFFFFF` → `#FAFAFA` in Light Mode; `#09090B` → `#121215` in Dark Mode) and crisp `1px` solid hairline borders (`#E4E4E7` in Light Mode; `#27272A` in Dark Mode). Modal overlays use a subtle dimmed backdrop (`bg-black/50`) without glassmorphism or backdrop blur.

## Shapes

Corner radii are restrained and architectural: `8px` for cards, panels, modals, and inputs; `6px` for buttons and segmented controls; `full` (`9999px`) for 6px status indicator dots and switch thumbs.

```yaml
rounded:
  button: 6px
  card: 8px
  input: 8px
  sm: 4px
  full: 9999px
```

## Motion & Micro-interaction

Interactions are instantaneous and crisp—100ms ease-out for button hover/active states and theme switches, 150ms for subtle tooltip reveals. Nothing loops or pulses decoratively.

```yaml
motion:
  state-change:
    duration: 100ms
    delay: 0ms
    timingFunction: ease-out
  surface-enter:
    duration: 150ms
    delay: 0ms
    timingFunction: cubic-bezier(0.2, 0, 0, 1)
```

## Voice & Content Strategy

Copy is direct, technical, and understated. Sentence case is used for all headings, labels, and buttons. Status is communicated with factual precision ("Operational", "Latency trending up", "Checked every 30s") without marketing hype or AI buzzwords. All timestamps, durations, and percentages use consistent tabular formatting (`99.98%`, `134 ms`, `14d 6h`).

## Components

Component implementations live as individual HTML sticker sheet files in
`components/`. Each file contains the canonical, styled HTML components with
`<!-- COMPONENT: name -->` comment markers. Read each file before use.

- **Button** → `@components/button.html` — `button-primary`, `button-icon`, `button-with-icon`
- **Card** → `@components/card.html` — `card-elevated`, `card-action`, `card-interactive`, `card-interactive-2`
- **Input Field** → `@components/input-field.html` — `input-field-text`, `input-field-icon`
- **Modal** → `@components/modal.html` — `modal-standard`, `modal-alert`, `modal-drawer`
- **Table** → `@components/table.html` — `table-standard`, `table-interactive`, `table-selectable`

## Do's and Don'ts

- **DO** use `Inter` exclusively and apply `tabular-nums` to every latency figure, percentage, and timestamp.
- **DO** use 1px hairline borders (`border-light-border dark:border-dark-border`) with zero heavy drop shadows.
- **DO** express status only with a 6px solid dot (`w-1.5 h-1.5 rounded-full`) paired with plain muted text.
- **DON'T** use colored status pills, badges, glowing neon elements, decorative icons, or "AI Risk" badges.
- **DON'T** use gradients, glassmorphism, or `backdrop-blur`.
