using System.Text;

namespace WinMon.Workers.WebMirror;

internal static class DashboardHtml
{
    public static readonly byte[] Utf8Bytes = Encoding.UTF8.GetBytes(Content);

    public const string Content = """"
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover" />
<meta name="color-scheme" content="dark light" />
<title>WinMon Cockpit | 局域网实时监控镜像</title>
<style>
:root {
  --bg-void: #060B12;
  --bg-radial-1: #122C3E;
  --bg-radial-2: #07101A;
  --bg-radial-3: #04080E;
  --surface-1: #0B131F;
  --surface-2: #101B2B;
  --surface-3: #162438;
  --panel-bg: linear-gradient(180deg, rgba(15, 26, 38, 0.94) 0%, rgba(8, 15, 23, 0.97) 100%);
  --panel-border: linear-gradient(135deg, rgba(0, 229, 255, 0.48) 0%, rgba(43, 93, 117, 0.55) 45%, rgba(28, 68, 92, 0.42) 100%);
  --panel-sheen: linear-gradient(90deg, transparent 0%, rgba(0, 229, 255, 0.55) 50%, transparent 100%);
  --panel-shadow: 0 12px 32px rgba(0, 0, 0, 0.45);
  --panel-radius: 2px;
  --panel-clip: polygon(12px 0, calc(100% - 12px) 0, 100% 12px, 100% calc(100% - 12px), calc(100% - 12px) 100%, 12px 100%, 0 calc(100% - 12px), 0 12px);
  --panel-clip-inner: polygon(11px 0, calc(100% - 11px) 0, 100% 11px, 100% calc(100% - 11px), calc(100% - 11px) 100%, 11px 100%, 0 calc(100% - 11px), 0 11px);
  --control-radius: 4px;
  --border-subtle: rgba(43, 93, 117, 0.55);
  --border-hairline: rgba(28, 68, 92, 0.65);
  --well-bg: rgba(6, 12, 20, 0.72);
  --text-primary: #EDF8FF;
  --text-secondary: #8EA7C4;
  --text-muted: #627B96;
  --accent: #00E5FF;
  --accent-bright: #66F3FF;
  --accent-soft: rgba(0, 229, 255, 0.14);
  --accent-border: rgba(0, 229, 255, 0.42);
  --secondary: #B44CFF;
  --secondary-bright: #D699FF;
  --secondary-soft: rgba(180, 76, 255, 0.15);
  --success: #00E5A0;
  --success-bright: #66FFC8;
  --success-soft: rgba(0, 229, 160, 0.14);
  --warning: #FF8C1A;
  --warning-bright: #FFB347;
  --warning-soft: rgba(255, 140, 26, 0.15);
  --danger: #FF335C;
  --danger-bright: #FF7A95;
  --danger-soft: rgba(255, 51, 92, 0.16);
  --on-accent: #060B12;
  --track: rgba(26, 46, 68, 0.85);
  --track-tick: rgba(0, 229, 255, 0.22);
  --grid-line: rgba(0, 229, 255, 0.08);
  --grid-canvas-opacity: 1;
  --header-beam-opacity: 1;
  --gauge-glow: url(#glow-soft);
  --font-sans: "Segoe UI Variable Text", "Segoe UI", -apple-system, BlinkMacSystemFont, "Microsoft YaHei UI", sans-serif;
  --font-hero: "Cascadia Mono", "JetBrains Mono", "SF Mono", Consolas, ui-monospace, monospace;
}

body[data-skin="PrecisionDark"] {
  --bg-void: #0D0E12;
  --bg-radial-1: #161B26;
  --bg-radial-2: #0F1116;
  --bg-radial-3: #0D0E12;
  --surface-1: #15171C;
  --surface-2: #1D2027;
  --surface-3: #252932;
  --panel-bg: linear-gradient(180deg, #1B1E25 0%, #14161B 100%);
  --panel-border: linear-gradient(180deg, rgba(255, 255, 255, 0.11) 0%, rgba(255, 255, 255, 0.05) 100%);
  --panel-sheen: linear-gradient(90deg, transparent 0%, rgba(255, 255, 255, 0.14) 50%, transparent 100%);
  --panel-shadow: 0 10px 28px rgba(0, 0, 0, 0.36);
  --panel-radius: 14px;
  --panel-clip: none;
  --panel-clip-inner: none;
  --control-radius: 8px;
  --border-subtle: #2C313B;
  --border-hairline: rgba(255, 255, 255, 0.08);
  --well-bg: rgba(13, 14, 18, 0.65);
  --text-primary: #F2F4F8;
  --text-secondary: #9CA3B2;
  --text-muted: #6C7485;
  --accent: #0A84FF;
  --accent-bright: #64B5FF;
  --accent-soft: rgba(10, 132, 255, 0.16);
  --accent-border: rgba(10, 132, 255, 0.42);
  --secondary: #5E5CE6;
  --secondary-bright: #9B99FF;
  --secondary-soft: rgba(94, 92, 230, 0.16);
  --success: #30D158;
  --success-bright: #6EE787;
  --success-soft: rgba(48, 209, 88, 0.15);
  --warning: #FF9F0A;
  --warning-bright: #FFD60A;
  --warning-soft: rgba(255, 159, 10, 0.16);
  --danger: #FF375F;
  --danger-bright: #FF859E;
  --danger-soft: rgba(255, 55, 95, 0.16);
  --on-accent: #FFFFFF;
  --track: #252932;
  --track-tick: rgba(156, 163, 178, 0.22);
  --grid-line: rgba(255, 255, 255, 0.06);
  --grid-canvas-opacity: 0;
  --header-beam-opacity: 0;
  --gauge-glow: none;
  --font-hero: "SF Pro Display", "Segoe UI Variable Display", -apple-system, "Segoe UI", "Microsoft YaHei UI", sans-serif;
}

body[data-skin="PrecisionLight"] {
  --bg-void: #ECEEF2;
  --bg-radial-1: #F7F9FC;
  --bg-radial-2: #ECEEF2;
  --bg-radial-3: #E4E7EE;
  --surface-1: #FFFFFF;
  --surface-2: #F4F5F8;
  --surface-3: #E8EAF0;
  --panel-bg: linear-gradient(180deg, #FFFFFF 0%, #FAFBFD 100%);
  --panel-border: linear-gradient(180deg, #D8DCE4 0%, #CFD4DF 100%);
  --panel-sheen: linear-gradient(90deg, transparent 0%, rgba(255, 255, 255, 0.9) 50%, transparent 100%);
  --panel-shadow: 0 1px 2px rgba(16, 24, 40, 0.05), 0 8px 24px rgba(16, 24, 40, 0.06);
  --panel-radius: 14px;
  --panel-clip: none;
  --panel-clip-inner: none;
  --control-radius: 8px;
  --border-subtle: #D5D9E2;
  --border-hairline: #E2E5EC;
  --well-bg: #F4F6FA;
  --text-primary: #181B22;
  --text-secondary: #5F6675;
  --text-muted: #7C8496;
  --accent: #007AFF;
  --accent-bright: #0062CC;
  --accent-soft: rgba(0, 122, 255, 0.11);
  --accent-border: rgba(0, 122, 255, 0.34);
  --secondary: #5856D6;
  --secondary-bright: #4240B8;
  --secondary-soft: rgba(88, 86, 214, 0.11);
  --success: #34C759;
  --success-bright: #21883C;
  --success-soft: rgba(52, 199, 89, 0.12);
  --warning: #FF9500;
  --warning-bright: #B25900;
  --warning-soft: rgba(255, 149, 0, 0.13);
  --danger: #FF2D55;
  --danger-bright: #C91D41;
  --danger-soft: rgba(255, 45, 85, 0.12);
  --on-accent: #FFFFFF;
  --track: #E5E8F0;
  --track-tick: rgba(95, 102, 117, 0.25);
  --grid-line: rgba(24, 27, 34, 0.07);
  --grid-canvas-opacity: 0;
  --header-beam-opacity: 0;
  --gauge-glow: none;
  --font-hero: "SF Pro Display", "Segoe UI Variable Display", -apple-system, "Segoe UI", "Microsoft YaHei UI", sans-serif;
}

*, *::before, *::after { box-sizing: border-box; margin: 0; padding: 0; }

html, body {
  min-height: 100%;
  background-color: var(--bg-void);
  color: var(--text-primary);
  font-family: var(--font-sans);
  font-size: 14px;
  line-height: 1.45;
  -webkit-font-smoothing: antialiased;
  overflow-x: hidden;
}

body {
  background-image: radial-gradient(ellipse 80% 55% at 50% 0%, var(--bg-radial-1) 0%, var(--bg-radial-2) 55%, var(--bg-radial-3) 100%);
  background-attachment: fixed;
  position: relative;
  transition: background-color 220ms ease, color 220ms ease;
}

/* Subtle architectural blueprint grid for CyberCockpit */
body::before {
  content: "";
  position: fixed;
  inset: 0;
  pointer-events: none;
  opacity: var(--grid-canvas-opacity);
  background-image:
    linear-gradient(to right, rgba(0, 229, 255, 0.055) 1px, transparent 1px),
    linear-gradient(to bottom, rgba(0, 229, 255, 0.055) 1px, transparent 1px);
  background-size: 36px 36px;
  mask-image: radial-gradient(ellipse 85% 75% at 50% 30%, #000 35%, transparent 100%);
  z-index: 0;
  transition: opacity 250ms ease;
}

/* Top cyan highlight beam in CyberCockpit */
body::after {
  content: "";
  position: fixed;
  top: 0;
  left: 0;
  right: 0;
  height: 2px;
  pointer-events: none;
  opacity: var(--header-beam-opacity);
  background: linear-gradient(90deg, transparent 5%, rgba(0, 229, 255, 0.85) 50%, transparent 95%);
  z-index: 50;
}

.tabular { font-variant-numeric: tabular-nums; }
.hidden { display: none !important; }

/* Unified Dual-Layer Chamfered / Glass Panel */
.panel {
  position: relative;
  padding: 1px;
  border-radius: var(--panel-radius);
  background: var(--panel-border);
  clip-path: var(--panel-clip);
  box-shadow: var(--panel-shadow);
  transition: transform 200ms ease, box-shadow 200ms ease;
}

.panel-inner {
  position: relative;
  height: 100%;
  border-radius: calc(var(--panel-radius) - 1px);
  background: var(--panel-bg);
  clip-path: var(--panel-clip-inner);
  padding: 16px;
  overflow: hidden;
}

.panel-inner::before {
  content: "";
  position: absolute;
  top: 0;
  left: 12%;
  right: 12%;
  height: 1px;
  background: var(--panel-sheen);
  pointer-events: none;
}

/* Icon Badge */
.icon-badge {
  width: 28px;
  height: 28px;
  border-radius: var(--control-radius);
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  border: 1px solid var(--accent-border);
  background: var(--accent-soft);
  color: var(--accent-bright);
}
.icon-badge.secondary { border-color: rgba(180, 76, 255, 0.42); background: var(--secondary-soft); color: var(--secondary-bright); }
.icon-badge.success { border-color: rgba(0, 229, 160, 0.4); background: var(--success-soft); color: var(--success-bright); }
.icon-badge.warning { border-color: rgba(255, 140, 26, 0.42); background: var(--warning-soft); color: var(--warning-bright); }
.icon-badge.danger { border-color: rgba(255, 51, 92, 0.45); background: var(--danger-soft); color: var(--danger-bright); }
body[data-skin="PrecisionLight"] .icon-badge.secondary { border-color: rgba(88, 86, 214, 0.28); }
body[data-skin="PrecisionLight"] .icon-badge.success { border-color: rgba(52, 199, 89, 0.3); }
body[data-skin="PrecisionLight"] .icon-badge.warning { border-color: rgba(255, 149, 0, 0.34); }

.icon-svg {
  width: 15px;
  height: 15px;
  fill: none;
  stroke: currentColor;
  stroke-width: 1.55;
  stroke-linecap: round;
  stroke-linejoin: round;
  flex-shrink: 0;
}

/* Skin Segmented Control */
.skin-switcher {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  padding: 3px;
  border-radius: var(--control-radius);
  background: var(--well-bg);
  border: 1px solid var(--border-subtle);
}

.skin-btn {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  border: 1px solid transparent;
  background: transparent;
  color: var(--text-secondary);
  padding: 5px 10px;
  border-radius: calc(var(--control-radius) - 2px);
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
  transition: background 160ms ease, color 160ms ease, border-color 160ms ease;
  white-space: nowrap;
}

.skin-btn:hover { color: var(--text-primary); background: rgba(128, 150, 180, 0.12); }
.skin-btn.active {
  background: var(--accent-soft);
  color: var(--accent-bright);
  border-color: var(--accent-border);
}
.skin-btn:focus-visible, .btn:focus-visible, .input-field:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}

/* Buttons */
.btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 7px;
  border-radius: var(--control-radius);
  font-family: var(--font-sans);
  font-size: 13px;
  font-weight: 600;
  padding: 8px 14px;
  cursor: pointer;
  border: 1px solid var(--border-subtle);
  background: var(--surface-2);
  color: var(--text-primary);
  transition: background 160ms ease, border-color 160ms ease, transform 120ms ease, opacity 160ms ease;
}
.btn:hover:not(:disabled) { border-color: var(--accent-border); background: var(--surface-3); }
.btn:active:not(:disabled) { transform: translateY(1px); }
.btn:disabled { opacity: 0.55; cursor: not-allowed; }

.btn-primary {
  background: var(--accent);
  border-color: var(--accent);
  color: var(--on-accent);
  padding: 10px 18px;
  font-size: 14px;
}
.btn-primary:hover:not(:disabled) { filter: brightness(1.08); background: var(--accent); border-color: var(--accent); }

.btn-ghost {
  background: transparent;
  border-color: var(--border-subtle);
  padding: 6px 11px;
  font-size: 12px;
  color: var(--text-secondary);
}
.btn-ghost:hover:not(:disabled) { color: var(--danger-bright); border-color: rgba(255, 51, 92, 0.45); background: var(--danger-soft); }

/* ================= AUTH OVERLAY ================= */
.auth-shell {
  position: relative;
  z-index: 10;
  min-height: 100vh;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 24px 16px;
}

.auth-top-bar {
  position: fixed;
  top: 16px;
  right: 16px;
  z-index: 20;
}

.auth-card-wrap {
  width: 100%;
  max-width: 420px;
}

.auth-card-inner {
  padding: 28px 26px 24px;
}

.auth-emblem {
  width: 52px;
  height: 52px;
  border-radius: 12px;
  margin: 0 auto 16px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: var(--accent-soft);
  border: 1px solid var(--accent-border);
  color: var(--accent-bright);
  box-shadow: 0 0 28px var(--accent-soft);
}

.auth-emblem .icon-svg { width: 26px; height: 26px; }

.auth-title {
  text-align: center;
  font-family: var(--font-hero);
  font-size: 20px;
  font-weight: 700;
  letter-spacing: 0.02em;
  margin-bottom: 6px;
}

.auth-sub {
  text-align: center;
  font-size: 13px;
  color: var(--text-secondary);
  margin-bottom: 20px;
}

.auth-pill {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  margin: 0 auto 20px;
  padding: 4px 10px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
  letter-spacing: 0.03em;
  color: var(--accent-bright);
  background: var(--accent-soft);
  border: 1px solid var(--accent-border);
}

.auth-pill-row { display: flex; justify-content: center; }

.field-label {
  display: block;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
  margin-bottom: 7px;
}

.input-group {
  position: relative;
  display: flex;
  align-items: center;
  margin-bottom: 14px;
}

.input-icon-left {
  position: absolute;
  left: 12px;
  color: var(--text-muted);
  pointer-events: none;
  display: flex;
}

.input-field {
  width: 100%;
  padding: 11px 40px 11px 36px;
  border-radius: var(--control-radius);
  border: 1px solid var(--border-subtle);
  background: var(--well-bg);
  color: var(--text-primary);
  font-family: var(--font-hero);
  font-size: 14px;
  letter-spacing: 0.04em;
  transition: border-color 160ms ease, box-shadow 160ms ease;
}

.input-field:focus {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--accent-soft);
}

.eye-btn {
  position: absolute;
  right: 8px;
  border: none;
  background: transparent;
  color: var(--text-secondary);
  width: 28px;
  height: 28px;
  border-radius: 6px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  cursor: pointer;
}
.eye-btn:hover { color: var(--text-primary); background: rgba(128, 150, 180, 0.12); }

.auth-submit { width: 100%; margin-top: 2px; }

.auth-alert {
  margin-top: 14px;
  padding: 10px 12px;
  border-radius: var(--control-radius);
  font-size: 12px;
  line-height: 1.45;
  display: flex;
  align-items: flex-start;
  gap: 8px;
  border: 1px solid transparent;
}
.auth-alert.error { background: var(--danger-soft); border-color: rgba(255, 51, 92, 0.38); color: var(--danger-bright); }
.auth-alert.warn { background: var(--warning-soft); border-color: rgba(255, 140, 26, 0.42); color: var(--warning-bright); }
.auth-alert.info { background: var(--accent-soft); border-color: var(--accent-border); color: var(--accent-bright); }

.auth-foot {
  margin-top: 18px;
  padding-top: 14px;
  border-top: 1px solid var(--border-hairline);
  font-size: 11px;
  color: var(--text-muted);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

/* ================= COCKPIT LAYOUT ================= */
.cockpit {
  position: relative;
  z-index: 1;
  max-width: 1480px;
  margin: 0 auto;
  padding: 14px 18px 28px;
}

/* Header */
.topbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 14px;
  margin-bottom: 14px;
  border-radius: var(--panel-radius);
  background: var(--panel-bg);
  border: 1px solid var(--border-subtle);
  box-shadow: var(--panel-shadow);
}

.brand-group {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.brand-title {
  font-family: var(--font-hero);
  font-size: 15px;
  font-weight: 700;
  letter-spacing: 0.05em;
}

.status-pill {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 3px 9px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.04em;
  border: 1px solid var(--border-subtle);
  background: var(--well-bg);
  color: var(--text-secondary);
}

.status-pill.live { color: var(--success-bright); background: var(--success-soft); border-color: rgba(0, 229, 160, 0.36); }
.status-pill.reconnecting { color: var(--warning-bright); background: var(--warning-soft); border-color: rgba(255, 140, 26, 0.42); }
.status-pill.revoked { color: var(--danger-bright); background: var(--danger-soft); border-color: rgba(255, 51, 92, 0.42); }

.status-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: currentColor;
  box-shadow: 0 0 8px currentColor;
}
.status-pill.live .status-dot { animation: pulse-dot 2s ease-in-out infinite; }

@keyframes pulse-dot {
  0%, 100% { opacity: 1; transform: scale(1); }
  50% { opacity: 0.45; transform: scale(0.82); }
}

.host-strip {
  display: flex;
  align-items: center;
  gap: 14px;
  color: var(--text-secondary);
  font-size: 12px;
}

.host-item {
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.controls-group {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

/* Section Grids */
.gauge-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 14px;
  margin-bottom: 14px;
}

.stage-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.32fr) minmax(0, 1fr);
  gap: 14px;
  margin-bottom: 14px;
}

.io-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 14px;
}

/* Panel Header */
.p-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 12px;
}

.p-head-left {
  display: flex;
  align-items: center;
  gap: 9px;
  min-width: 0;
}

.p-title {
  font-family: var(--font-hero);
  font-size: 13px;
  font-weight: 700;
  letter-spacing: 0.05em;
  text-transform: uppercase;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.p-tag {
  font-family: var(--font-hero);
  font-size: 11px;
  font-weight: 600;
  padding: 2px 8px;
  border-radius: var(--control-radius);
  background: var(--well-bg);
  border: 1px solid var(--border-hairline);
  color: var(--text-secondary);
  white-space: nowrap;
}

/* Radial Dual-Ring Gauge Card */
.gauge-body {
  display: flex;
  flex-direction: column;
  align-items: center;
}

.gauge-svg-wrap {
  position: relative;
  width: 156px;
  height: 156px;
  margin: 2px auto 12px;
}

.gauge-svg {
  width: 100%;
  height: 100%;
  overflow: visible;
}

.ring-tick {
  fill: none;
  stroke: var(--track-tick);
  stroke-width: 1.25;
  stroke-dasharray: 2 5.2;
}

.ring-track {
  fill: none;
  stroke: var(--track);
  stroke-linecap: round;
}

.ring-arc {
  fill: none;
  stroke-linecap: round;
  transition: stroke-dashoffset 450ms cubic-bezier(0.22, 1, 0.36, 1), stroke 260ms ease;
  filter: var(--gauge-glow);
}

.ring-inner-track {
  fill: none;
  stroke: var(--track);
  opacity: 0.65;
  stroke-linecap: round;
}

.ring-inner-arc {
  fill: none;
  stroke-linecap: round;
  transition: stroke-dashoffset 450ms cubic-bezier(0.22, 1, 0.36, 1);
  opacity: 0.88;
}

.gauge-center {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  pointer-events: none;
}

.gauge-value {
  font-family: var(--font-hero);
  font-size: 27px;
  font-weight: 700;
  line-height: 1.08;
  letter-spacing: -0.02em;
}

.gauge-sub {
  margin-top: 3px;
  font-size: 10px;
  font-weight: 700;
  letter-spacing: 0.1em;
  color: var(--text-muted);
  text-transform: uppercase;
}

.gauge-micro {
  margin-top: 2px;
  font-family: var(--font-hero);
  font-size: 11px;
  color: var(--text-secondary);
}

.metric-foot {
  width: 100%;
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
  padding-top: 10px;
  border-top: 1px solid var(--border-hairline);
}

.pill-stat {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 6px 9px;
  border-radius: var(--control-radius);
  background: var(--well-bg);
  border: 1px solid var(--border-hairline);
  min-width: 0;
}

.pill-stat-k {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 11px;
  color: var(--text-secondary);
  white-space: nowrap;
}

.pill-stat-v {
  font-family: var(--font-hero);
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

/* Fan spin */
@keyframes fan-spin {
  from { transform: rotate(0deg); }
  to { transform: rotate(360deg); }
}
.fan-spinning {
  animation: fan-spin 2.2s linear infinite;
  transform-origin: center;
}

/* Canvas Charts */
.chart-legend {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.legend-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text-secondary);
}

.legend-swatch {
  width: 10px;
  height: 3px;
  border-radius: 2px;
}

.legend-val {
  font-family: var(--font-hero);
  font-weight: 700;
  color: var(--text-primary);
}

.chart-well {
  position: relative;
  width: 100%;
  height: 214px;
  border-radius: var(--control-radius);
  background: var(--well-bg);
  border: 1px solid var(--border-hairline);
  overflow: hidden;
}

.chart-well.compact { height: 172px; }

.chart-well canvas {
  width: 100%;
  height: 100%;
  display: block;
  cursor: crosshair;
}

.chart-tooltip {
  position: absolute;
  top: 8px;
  left: 10px;
  pointer-events: none;
  padding: 5px 9px;
  border-radius: 6px;
  background: rgba(8, 14, 24, 0.88);
  border: 1px solid var(--border-subtle);
  color: #EDF8FF;
  font-family: var(--font-hero);
  font-size: 11px;
  line-height: 1.4;
  white-space: nowrap;
  opacity: 0;
  transition: opacity 120ms ease;
  z-index: 4;
}
body[data-skin="PrecisionLight"] .chart-tooltip {
  background: rgba(255, 255, 255, 0.94);
  color: #181B22;
  box-shadow: 0 4px 12px rgba(16, 24, 40, 0.12);
}
.chart-tooltip.visible { opacity: 1; }

/* Core Matrix + Thermal Sensors */
.cores-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 7px 10px;
  margin-bottom: 12px;
}

.core-cell {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.core-meta {
  display: flex;
  justify-content: space-between;
  font-family: var(--font-hero);
  font-size: 10px;
  color: var(--text-secondary);
}

.core-meta strong { color: var(--text-primary); font-weight: 700; }

.led-track {
  height: 6px;
  border-radius: 2px;
  background: var(--track);
  overflow: hidden;
  position: relative;
}

.led-fill {
  height: 100%;
  border-radius: 2px;
  background: var(--accent);
  transition: width 360ms ease, background-color 240ms ease;
}

.led-track::after {
  content: "";
  position: absolute;
  inset: 0;
  background-image: repeating-linear-gradient(90deg, transparent 0, transparent 5px, rgba(0, 0, 0, 0.35) 5px, rgba(0, 0, 0, 0.35) 7px);
  pointer-events: none;
}
body[data-skin="PrecisionLight"] .led-track::after {
  background-image: repeating-linear-gradient(90deg, transparent 0, transparent 5px, rgba(255, 255, 255, 0.65) 5px, rgba(255, 255, 255, 0.65) 7px);
}

.sensor-strip {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
  padding-top: 10px;
  border-top: 1px solid var(--border-hairline);
}

.sensor-tile {
  padding: 7px 9px;
  border-radius: var(--control-radius);
  background: var(--well-bg);
  border: 1px solid var(--border-hairline);
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.sensor-tile-k {
  display: flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
  color: var(--text-secondary);
}

.sensor-tile-v {
  font-family: var(--font-hero);
  font-size: 14px;
  font-weight: 700;
  color: var(--text-primary);
}

/* I/O Hero Strip inside Network & Disk cards */
.io-kpi-row {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
  margin-bottom: 10px;
}

.io-kpi {
  padding: 7px 10px;
  border-radius: var(--control-radius);
  background: var(--well-bg);
  border: 1px solid var(--border-hairline);
}

.io-kpi-label {
  font-size: 11px;
  color: var(--text-secondary);
  margin-bottom: 2px;
}

.io-kpi-val {
  font-family: var(--font-hero);
  font-size: 15px;
  font-weight: 700;
}

/* Footer */
.cockpit-foot {
  margin-top: 14px;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  font-size: 11px;
  color: var(--text-muted);
  padding: 0 4px;
}

/* Responsive Breakpoints */
@media (max-width: 1180px) {
  .gauge-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .stage-grid { grid-template-columns: 1fr; }
}

@media (max-width: 820px) {
  .io-grid { grid-template-columns: 1fr; }
  .host-strip { display: none; }
}

@media (max-width: 560px) {
  .cockpit { padding: 10px 10px 22px; }
  .gauge-grid { grid-template-columns: 1fr; }
  .cores-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .sensor-strip { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .io-kpi-row { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .skin-btn span { display: none; }
  .topbar { padding: 10px; }
}

@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after {
    animation-duration: 0.01ms !important;
    animation-iteration-count: 1 !important;
    transition-duration: 0.01ms !important;
  }
}
</style>
</head>
<body data-skin="CyberCockpit">

<!-- Shared SVG Filter & Gradient Definitions -->
<svg width="0" height="0" style="position:absolute;pointer-events:none;" aria-hidden="true">
  <defs>
    <filter id="glow-soft" x="-30%" y="-30%" width="160%" height="160%">
      <feGaussianBlur stdDeviation="2.8" result="blur" />
      <feMerge>
        <feMergeNode in="blur" />
        <feMergeNode in="SourceGraphic" />
      </feMerge>
    </filter>
    <linearGradient id="grad-cpu" x1="0%" y1="0%" x2="100%" y2="100%">
      <stop offset="0%" style="stop-color:var(--accent-bright)" />
      <stop offset="100%" style="stop-color:var(--accent)" />
    </linearGradient>
    <linearGradient id="grad-gpu" x1="0%" y1="0%" x2="100%" y2="100%">
      <stop offset="0%" style="stop-color:var(--secondary-bright)" />
      <stop offset="100%" style="stop-color:var(--secondary)" />
    </linearGradient>
    <linearGradient id="grad-mem" x1="0%" y1="0%" x2="100%" y2="100%">
      <stop offset="0%" style="stop-color:var(--success-bright)" />
      <stop offset="100%" style="stop-color:var(--success)" />
    </linearGradient>
    <linearGradient id="grad-therm" x1="0%" y1="0%" x2="100%" y2="100%">
      <stop offset="0%" style="stop-color:var(--warning-bright)" />
      <stop offset="100%" style="stop-color:var(--warning)" />
    </linearGradient>
  </defs>
</svg>

<!-- ================= TOKEN SIGN-IN OVERLAY ================= -->
<div id="authShell" class="auth-shell">
  <div class="auth-top-bar">
    <div class="skin-switcher" role="radiogroup" aria-label="界面皮肤切换">
      <button type="button" class="skin-btn" data-skin-pick="CyberCockpit" title="赛博监控舱">
        <svg class="icon-svg" viewBox="0 0 16 16"><path d="M8 1.5L14 5v6l-6 3.5L2 11V5zM5.5 8h5M8 5.5v5"/></svg>
        <span>Cyber</span>
      </button>
      <button type="button" class="skin-btn" data-skin-pick="PrecisionDark" title="精密深色">
        <svg class="icon-svg" viewBox="0 0 16 16"><path d="M11.8 10.5A5.2 5.2 0 0 1 5.5 4.2a5.6 5.6 0 1 0 6.3 6.3z"/></svg>
        <span>Dark</span>
      </button>
      <button type="button" class="skin-btn" data-skin-pick="PrecisionLight" title="精密浅色">
        <svg class="icon-svg" viewBox="0 0 16 16"><circle cx="8" cy="8" r="3"/><path d="M8 1.2v1.8M8 13v1.8M1.2 8H3M13 8h1.8M3.2 3.2l1.3 1.3M11.5 11.5l1.3 1.3M12.8 3.2l-1.3 1.3M4.5 11.5l-1.3 1.3"/></svg>
        <span>Light</span>
      </button>
    </div>
  </div>

  <div class="auth-card-wrap">
    <div class="panel">
      <div class="panel-inner auth-card-inner">
        <div class="auth-emblem">
          <svg class="icon-svg" viewBox="0 0 16 16"><path d="M8 1.5L13.5 3.5V8c0 3.5-2.5 5.5-5.5 6.5C5 13.5 2.5 11.5 2.5 8V3.5z"/><path d="M6 8l1.5 1.5L10.5 6"/></svg>
        </div>
        <h1 class="auth-title">WINMON COCKPIT</h1>
        <p class="auth-sub">Windows 监视器局域网只读监控镜像</p>
        <div class="auth-pill-row">
          <span class="auth-pill">
            <svg class="icon-svg" style="width:12px;height:12px" viewBox="0 0 16 16"><rect x="3" y="7" width="10" height="7" rx="1.5"/><path d="M5.5 7V5a2.5 2.5 0 0 1 5 0v2"/></svg>
            HttpOnly 会话认证 | 零 URL 凭据
          </span>
        </div>

        <form id="authForm" autocomplete="off">
          <label class="field-label" for="tokInput">访问令牌 (Access Token)</label>
          <div class="input-group">
            <span class="input-icon-left">
              <svg class="icon-svg" viewBox="0 0 16 16"><rect x="3" y="7" width="10" height="7" rx="1.5"/><path d="M5.5 7V5a2.5 2.5 0 0 1 5 0v2"/></svg>
            </span>
            <input id="tokInput" class="input-field" type="password" placeholder="粘贴桌面端设置页中的访问 Token" autocomplete="current-password" spellcheck="false" />
            <button id="toggleEye" type="button" class="eye-btn" aria-label="显示或隐藏令牌" title="显示或隐藏令牌">
              <svg class="icon-svg" viewBox="0 0 16 16"><path d="M1.5 8s2.5-4.5 6.5-4.5S14.5 8 14.5 8s-2.5 4.5-6.5 4.5S1.5 8 1.5 8z"/><circle cx="8" cy="8" r="1.8"/></svg>
            </button>
          </div>
          <button id="btnSignIn" type="submit" class="btn btn-primary auth-submit">
            <svg class="icon-svg" viewBox="0 0 16 16"><path d="M1 8h3l2-5 3 10 2-6h4"/></svg>
            <span id="btnSignInText">验证并进入监控舱</span>
          </button>
        </form>

        <div id="authNotice" class="auth-alert hidden" role="alert">
          <svg class="icon-svg" style="margin-top:1px" viewBox="0 0 16 16"><circle cx="8" cy="8" r="6.5"/><path d="M8 4.8v3.8M8 11.2h.01"/></svg>
          <span id="authNoticeText"></span>
        </div>

        <div class="auth-foot">
          <span>只读遥测流 SSE</span>
          <span>令牌轮换即时吊销</span>
        </div>
      </div>
    </div>
  </div>
</div>

<!-- ================= LIVE COCKPIT DASHBOARD ================= -->
<div id="cockpit" class="cockpit hidden">
  <header class="topbar">
    <div class="brand-group">
      <div class="icon-badge">
        <svg class="icon-svg" viewBox="0 0 16 16"><path d="M1 8h3l2-5 3 10 2-6h4"/></svg>
      </div>
      <span class="brand-title">WINMON COCKPIT</span>
      <span id="connPill" class="status-pill live">
        <span class="status-dot"></span>
        <span id="connText">LIVE / 1S</span>
      </span>
      <div class="host-strip">
        <span class="host-item" title="主机名称">
          <svg class="icon-svg" viewBox="0 0 16 16"><rect x="2" y="3" width="12" height="8" rx="1.2"/><path d="M5.5 13.5h5M8 11v2.5"/></svg>
          <span id="vHost" class="tabular">--</span>
        </span>
        <span class="host-item" title="系统运行时长">
          <svg class="icon-svg" viewBox="0 0 16 16"><circle cx="8" cy="8" r="6"/><path d="M8 4.5V8l2.5 1.5"/></svg>
          <span id="vUptime" class="tabular">0h 00m</span>
        </span>
      </div>
    </div>

    <div class="controls-group">
      <div class="skin-switcher" role="radiogroup" aria-label="界面皮肤切换">
        <button type="button" class="skin-btn" data-skin-pick="CyberCockpit" title="赛博监控舱">
          <svg class="icon-svg" viewBox="0 0 16 16"><path d="M8 1.5L14 5v6l-6 3.5L2 11V5zM5.5 8h5M8 5.5v5"/></svg>
          <span>Cyber</span>
        </button>
        <button type="button" class="skin-btn" data-skin-pick="PrecisionDark" title="精密深色">
          <svg class="icon-svg" viewBox="0 0 16 16"><path d="M11.8 10.5A5.2 5.2 0 0 1 5.5 4.2a5.6 5.6 0 1 0 6.3 6.3z"/></svg>
          <span>Dark</span>
        </button>
        <button type="button" class="skin-btn" data-skin-pick="PrecisionLight" title="精密浅色">
          <svg class="icon-svg" viewBox="0 0 16 16"><circle cx="8" cy="8" r="3"/><path d="M8 1.2v1.8M8 13v1.8M1.2 8H3M13 8h1.8M3.2 3.2l1.3 1.3M11.5 11.5l1.3 1.3M12.8 3.2l-1.3 1.3M4.5 11.5l-1.3 1.3"/></svg>
          <span>Light</span>
        </button>
      </div>

      <button id="btnLogout" type="button" class="btn btn-ghost" title="退出当前镜像会话">
        <svg class="icon-svg" viewBox="0 0 16 16"><path d="M6 2.5H3.5A1.5 1.5 0 0 0 2 4v8a1.5 1.5 0 0 0 1.5 1.5H6M10.5 11.5L14 8l-3.5-3.5M14 8H6"/></svg>
        <span>退出</span>
      </button>
    </div>
  </header>

  <!-- ROW 1: 4 GLOWING DUAL-RING RADIAL GAUGES -->
  <section class="gauge-grid" aria-label="核心硬件仪表盘">
    <!-- CPU Gauge -->
    <article class="panel">
      <div class="panel-inner gauge-body">
        <div class="p-head" style="width:100%">
          <div class="p-head-left">
            <span class="icon-badge">
              <svg class="icon-svg" viewBox="0 0 16 16"><rect x="3.5" y="3.5" width="9" height="9" rx="1"/><rect x="5.8" y="5.8" width="4.4" height="4.4"/><path d="M5.5 1v2.5M8 1v2.5M10.5 1v2.5M5.5 12.5V15M8 12.5V15M10.5 12.5V15M1 5.5h2.5M1 8h2.5M1 10.5h2.5M12.5 5.5H15M12.5 8H15M12.5 10.5H15"/></svg>
            </span>
            <span class="p-title">处理器 CPU</span>
          </div>
          <span id="tagCpuCores" class="p-tag tabular">--T</span>
        </div>
        <div class="gauge-svg-wrap">
          <svg class="gauge-svg" viewBox="0 0 160 160">
            <circle class="ring-tick" cx="80" cy="80" r="73" />
            <circle class="ring-track" cx="80" cy="80" r="61" stroke-width="9" />
            <circle id="arcCpu" class="ring-arc" cx="80" cy="80" r="61" stroke-width="9" stroke="url(#grad-cpu)" transform="rotate(-90 80 80)" stroke-dasharray="383.27" stroke-dashoffset="383.27" />
            <circle class="ring-inner-track" cx="80" cy="80" r="49" stroke-width="4" />
            <circle id="arcCpuInner" class="ring-inner-arc" cx="80" cy="80" r="49" stroke-width="4" stroke="var(--warning)" transform="rotate(-90 80 80)" stroke-dasharray="307.88" stroke-dashoffset="307.88" />
          </svg>
          <div class="gauge-center">
            <div id="vCpu" class="gauge-value tabular" style="color:var(--accent-bright)">0.0%</div>
            <div class="gauge-sub">CPU LOAD</div>
            <div id="vCpuSub" class="gauge-micro tabular">内核 0.0%</div>
          </div>
        </div>
        <div class="metric-foot">
          <div class="pill-stat">
            <span class="pill-stat-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--accent-bright)" viewBox="0 0 16 16"><path d="M1 8h3l2-5 3 10 2-6h4"/></svg>
              主频
            </span>
            <span id="vCpuFreq" class="pill-stat-v tabular">-- MHz</span>
          </div>
          <div class="pill-stat">
            <span class="pill-stat-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--warning-bright)" viewBox="0 0 16 16"><path d="M9 1L3 9h5l-1 6 6-8H8z"/></svg>
              功耗
            </span>
            <span id="vCpuPower" class="pill-stat-v tabular">-- W</span>
          </div>
        </div>
      </div>
    </article>

    <!-- GPU Gauge -->
    <article class="panel">
      <div class="panel-inner gauge-body">
        <div class="p-head" style="width:100%">
          <div class="p-head-left">
            <span class="icon-badge secondary">
              <svg class="icon-svg" viewBox="0 0 16 16"><rect x="1.2" y="4" width="13.2" height="7.5" rx="1"/><circle cx="5" cy="7.75" r="2"/><circle cx="10.8" cy="7.75" r="2"/><path d="M2.6 11.5v2.2h6.8M14.4 6h1v3.5h-1"/></svg>
            </span>
            <span class="p-title">图形 GPU</span>
          </div>
          <span id="tagVram" class="p-tag tabular">VRAM --</span>
        </div>
        <div class="gauge-svg-wrap">
          <svg class="gauge-svg" viewBox="0 0 160 160">
            <circle class="ring-tick" cx="80" cy="80" r="73" />
            <circle class="ring-track" cx="80" cy="80" r="61" stroke-width="9" />
            <circle id="arcGpu" class="ring-arc" cx="80" cy="80" r="61" stroke-width="9" stroke="url(#grad-gpu)" transform="rotate(-90 80 80)" stroke-dasharray="383.27" stroke-dashoffset="383.27" />
            <circle class="ring-inner-track" cx="80" cy="80" r="49" stroke-width="4" />
            <circle id="arcVram" class="ring-inner-arc" cx="80" cy="80" r="49" stroke-width="4" stroke="var(--accent)" transform="rotate(-90 80 80)" stroke-dasharray="307.88" stroke-dashoffset="307.88" />
          </svg>
          <div class="gauge-center">
            <div id="vGpu" class="gauge-value tabular" style="color:var(--secondary-bright)">0.0%</div>
            <div class="gauge-sub">GPU 3D</div>
            <div id="vVramSub" class="gauge-micro tabular">显存 0%</div>
          </div>
        </div>
        <div class="metric-foot">
          <div class="pill-stat">
            <span class="pill-stat-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--secondary-bright)" viewBox="0 0 16 16"><rect x="1.5" y="4.5" width="13" height="6" rx="1"/><path d="M4 6.2v2.6M8 6.2v2.6M12 6.2v2.6M3.5 10.5v1.8M8 10.5v1.8M12.5 10.5v1.8"/></svg>
              显存
            </span>
            <span id="vVramDetail" class="pill-stat-v tabular">-- GB</span>
          </div>
          <div class="pill-stat">
            <span class="pill-stat-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--warning-bright)" viewBox="0 0 16 16"><path d="M9 1L3 9h5l-1 6 6-8H8z"/></svg>
              功耗
            </span>
            <span id="vGpuPower" class="pill-stat-v tabular">-- W</span>
          </div>
        </div>
      </div>
    </article>

    <!-- Memory Gauge -->
    <article class="panel">
      <div class="panel-inner gauge-body">
        <div class="p-head" style="width:100%">
          <div class="p-head-left">
            <span class="icon-badge success">
              <svg class="icon-svg" viewBox="0 0 16 16"><rect x="1.2" y="4.5" width="13.6" height="6" rx="1"/><path d="M3.8 6.2v2.6M7.9 6.2v2.6M12 6.2v2.6M2.8 10.5v2M6.2 10.5v2M9.8 10.5v2M13.2 10.5v2"/></svg>
            </span>
            <span class="p-title">物理内存 RAM</span>
          </div>
          <span id="tagMemTotal" class="p-tag tabular">-- GB</span>
        </div>
        <div class="gauge-svg-wrap">
          <svg class="gauge-svg" viewBox="0 0 160 160">
            <circle class="ring-tick" cx="80" cy="80" r="73" />
            <circle class="ring-track" cx="80" cy="80" r="61" stroke-width="9" />
            <circle id="arcMem" class="ring-arc" cx="80" cy="80" r="61" stroke-width="9" stroke="url(#grad-mem)" transform="rotate(-90 80 80)" stroke-dasharray="383.27" stroke-dashoffset="383.27" />
            <circle class="ring-inner-track" cx="80" cy="80" r="49" stroke-width="4" />
            <circle id="arcCommit" class="ring-inner-arc" cx="80" cy="80" r="49" stroke-width="4" stroke="var(--accent)" transform="rotate(-90 80 80)" stroke-dasharray="307.88" stroke-dashoffset="307.88" />
          </svg>
          <div class="gauge-center">
            <div id="vMem" class="gauge-value tabular" style="color:var(--success-bright)">0.0%</div>
            <div class="gauge-sub">MEMORY</div>
            <div id="vMemSub" class="gauge-micro tabular">0.0 / 0.0 GB</div>
          </div>
        </div>
        <div class="metric-foot">
          <div class="pill-stat">
            <span class="pill-stat-k">可用</span>
            <span id="vMemAvail" class="pill-stat-v tabular">-- GB</span>
          </div>
          <div class="pill-stat">
            <span class="pill-stat-k">已提交</span>
            <span id="vMemCommit" class="pill-stat-v tabular">-- GB</span>
          </div>
        </div>
      </div>
    </article>

    <!-- Thermal & Fan Gauge -->
    <article class="panel">
      <div class="panel-inner gauge-body">
        <div class="p-head" style="width:100%">
          <div class="p-head-left">
            <span class="icon-badge warning">
              <svg class="icon-svg" viewBox="0 0 16 16"><path d="M6.8 2.2a1.2 1.2 0 0 1 2.4 0v7.2a2.5 2.5 0 1 1-2.4 0z"/><path d="M8 6v4.6"/></svg>
            </span>
            <span class="p-title">温控散热 THERMAL</span>
          </div>
          <span id="tagThermalState" class="p-tag">NOMINAL</span>
        </div>
        <div class="gauge-svg-wrap">
          <svg class="gauge-svg" viewBox="0 0 160 160">
            <circle class="ring-tick" cx="80" cy="80" r="73" />
            <circle class="ring-track" cx="80" cy="80" r="61" stroke-width="9" />
            <circle id="arcTherm" class="ring-arc" cx="80" cy="80" r="61" stroke-width="9" stroke="url(#grad-therm)" transform="rotate(-90 80 80)" stroke-dasharray="383.27" stroke-dashoffset="383.27" />
            <circle class="ring-inner-track" cx="80" cy="80" r="49" stroke-width="4" />
            <circle id="arcGpuTherm" class="ring-inner-arc" cx="80" cy="80" r="49" stroke-width="4" stroke="var(--secondary)" transform="rotate(-90 80 80)" stroke-dasharray="307.88" stroke-dashoffset="307.88" />
          </svg>
          <div class="gauge-center">
            <div id="vTherm" class="gauge-value tabular" style="color:var(--warning-bright)">-- °C</div>
            <div class="gauge-sub">CPU PKG</div>
            <div id="vThermSub" class="gauge-micro tabular">GPU -- °C</div>
          </div>
        </div>
        <div class="metric-foot">
          <div class="pill-stat">
            <span class="pill-stat-k">
              <svg id="fanIconMain" class="icon-svg" style="width:13px;height:13px;color:var(--accent-bright)" viewBox="0 0 16 16"><circle cx="8" cy="8" r="1.4"/><path d="M8 6.6C8 2.8 11.6 2 12 5c.2 1.4-2 2.1-2.9 2.4M9.4 8c3.8 0 4.6 3.6 1.6 4-1.4.2-2.1-2-2.4-2.9M8 9.4c0 3.8-3.6 4.6-4 1.6-.2-1.4 2-2.1 2.9-2.4M6.6 8C2.8 8 2 4.4 5 4c1.4-.2 2.1 2 2.4 2.9"/></svg>
              主风扇
            </span>
            <span id="vFanRpm" class="pill-stat-v tabular">-- RPM</span>
          </div>
          <div class="pill-stat">
            <span class="pill-stat-k">核心电压</span>
            <span id="vCpuVolt" class="pill-stat-v tabular">-- V</span>
          </div>
        </div>
      </div>
    </article>
  </section>

  <!-- ROW 2: COMPUTE OSCILLOSCOPE + CORE MATRIX & SENSOR BAY -->
  <section class="stage-grid" aria-label="实时算力走势与核心传感器">
    <article class="panel">
      <div class="panel-inner">
        <div class="p-head">
          <div class="p-head-left">
            <span class="icon-badge">
              <svg class="icon-svg" viewBox="0 0 16 16"><path d="M1 8h3l2-5 3 10 2-6h4"/></svg>
            </span>
            <span class="p-title">算力负载走势 (60S)</span>
          </div>
          <div class="chart-legend">
            <span class="legend-item"><span class="legend-swatch" style="background:var(--accent)"></span>CPU <span id="legCpu" class="legend-val tabular">0.0%</span></span>
            <span class="legend-item"><span class="legend-swatch" style="background:var(--secondary)"></span>GPU <span id="legGpu" class="legend-val tabular">0.0%</span></span>
          </div>
        </div>
        <div class="chart-well" id="wrapCompute">
          <canvas id="chartCompute"></canvas>
          <div class="chart-tooltip" id="tipCompute"></div>
        </div>
      </div>
    </article>

    <article class="panel">
      <div class="panel-inner">
        <div class="p-head">
          <div class="p-head-left">
            <span class="icon-badge warning">
              <svg class="icon-svg" viewBox="0 0 16 16"><rect x="3.5" y="3.5" width="9" height="9" rx="1"/><path d="M6 6h4v4H6zM5.5 1v2.5M10.5 1v2.5M5.5 12.5V15M10.5 12.5V15M1 5.5h2.5M1 10.5h2.5M12.5 5.5H15M12.5 10.5H15"/></svg>
            </span>
            <span class="p-title">多核负载矩阵 &amp; 传感器舱</span>
          </div>
          <span id="tagPeakCore" class="p-tag tabular">PEAK --</span>
        </div>

        <div id="coresGrid" class="cores-grid"></div>

        <div class="sensor-strip">
          <div class="sensor-tile">
            <span class="sensor-tile-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--warning-bright)" viewBox="0 0 16 16"><path d="M6.8 2.2a1.2 1.2 0 0 1 2.4 0v7.2a2.5 2.5 0 1 1-2.4 0z"/></svg>
              GPU 热点
            </span>
            <span id="sGpuHotspot" class="sensor-tile-v tabular">-- °C</span>
          </div>
          <div class="sensor-tile">
            <span class="sensor-tile-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--accent-bright)" viewBox="0 0 16 16"><ellipse cx="8" cy="4" rx="5.5" ry="1.8"/><path d="M2.5 4v8c0 1 2.5 1.8 5.5 1.8s5.5-.8 5.5-1.8V4"/></svg>
              硬盘温度
            </span>
            <span id="sStorageTemp" class="sensor-tile-v tabular">-- °C</span>
          </div>
          <div class="sensor-tile">
            <span class="sensor-tile-k">
              <svg class="icon-svg" style="width:12px;height:12px;color:var(--secondary-bright)" viewBox="0 0 16 16"><circle cx="8" cy="8" r="1.4"/><path d="M8 6.6C8 2.8 11.6 2 12 5M9.4 8c3.8 0 4.6 3.6 1.6 4M8 9.4c0 3.8-3.6 4.6-4 1.6M6.6 8C2.8 8 2 4.4 5 4"/></svg>
              GPU 风扇
            </span>
            <span id="sGpuFan" class="sensor-tile-v tabular">-- RPM</span>
          </div>
        </div>
      </div>
    </article>
  </section>

  <!-- ROW 3: NETWORK THROUGHPUT + STORAGE I/O TELEMETRY -->
  <section class="io-grid" aria-label="网络与存储吞吐遥测">
    <!-- Network -->
    <article class="panel">
      <div class="panel-inner">
        <div class="p-head">
          <div class="p-head-left">
            <span class="icon-badge success">
              <svg class="icon-svg" viewBox="0 0 16 16"><path d="M1.8 9.5a8.8 8.8 0 0 1 12.4 0M4.1 11.5a5.5 5.5 0 0 1 7.8 0M8 14V8M5.5 14h5"/><circle cx="8" cy="7.5" r="0.9"/></svg>
            </span>
            <span class="p-title">网络吞吐 NETWORK</span>
          </div>
          <div class="chart-legend">
            <span class="legend-item"><span class="legend-swatch" style="background:var(--success)"></span>下行</span>
            <span class="legend-item"><span class="legend-swatch" style="background:var(--warning)"></span>上行</span>
          </div>
        </div>

        <div class="io-kpi-row">
          <div class="io-kpi">
            <div class="io-kpi-label">下行速度 (Rx)</div>
            <div id="vNetRx" class="io-kpi-val tabular" style="color:var(--success-bright)">0 KB/s</div>
          </div>
          <div class="io-kpi">
            <div class="io-kpi-label">上行速度 (Tx)</div>
            <div id="vNetTx" class="io-kpi-val tabular" style="color:var(--warning-bright)">0 KB/s</div>
          </div>
          <div class="io-kpi">
            <div class="io-kpi-label">累计下行 / 上行</div>
            <div id="vNetTotal" class="io-kpi-val tabular" style="font-size:12px;padding-top:3px">0.0 / 0.0 GB</div>
          </div>
        </div>

        <div class="chart-well compact" id="wrapNet">
          <canvas id="chartNet"></canvas>
          <div class="chart-tooltip" id="tipNet"></div>
        </div>
      </div>
    </article>

    <!-- Disk I/O -->
    <article class="panel">
      <div class="panel-inner">
        <div class="p-head">
          <div class="p-head-left">
            <span class="icon-badge warning">
              <svg class="icon-svg" viewBox="0 0 16 16"><ellipse cx="8" cy="3.8" rx="5.5" ry="1.8"/><path d="M2.5 3.8v8.4c0 1 2.5 1.8 5.5 1.8s5.5-.8 5.5-1.8V3.8M2.5 6.8c0 1 2.5 1.8 5.5 1.8s5.5-.8 5.5-1.8M2.5 9.6c0 1 2.5 1.8 5.5 1.8s5.5-.8 5.5-1.8"/></svg>
            </span>
            <span class="p-title">磁盘吞吐 DISK I/O</span>
          </div>
          <span id="tagDiskActive" class="p-tag tabular">活动 0%</span>
        </div>

        <div class="io-kpi-row">
          <div class="io-kpi">
            <div class="io-kpi-label">读取速率 (Read)</div>
            <div id="vDiskRead" class="io-kpi-val tabular" style="color:var(--accent-bright)">0 KB/s</div>
          </div>
          <div class="io-kpi">
            <div class="io-kpi-label">写入速率 (Write)</div>
            <div id="vDiskWrite" class="io-kpi-val tabular" style="color:var(--secondary-bright)">0 KB/s</div>
          </div>
          <div class="io-kpi">
            <div class="io-kpi-label">主板温度</div>
            <div id="vMoboTemp" class="io-kpi-val tabular">-- °C</div>
          </div>
        </div>

        <div class="chart-well compact" id="wrapDisk">
          <canvas id="chartDisk"></canvas>
          <div class="chart-tooltip" id="tipDisk"></div>
        </div>
      </div>
    </article>
  </section>

  <footer class="cockpit-foot">
    <span>WinMon WebMirror 只读安全镜像 | HttpOnly 会话隔离</span>
    <span id="vFootMeta" class="tabular">在线客户端 1 | 更新时间 --:--:--</span>
  </footer>
</div>

<script>
(() => {
  "use strict";

  const HISTORY_LEN = 60;
  const OUTER_CIRC = 2 * Math.PI * 61;
  const INNER_CIRC = 2 * Math.PI * 49;
  const SKIN_STORAGE_KEY = "winmon_skin";
  const VALID_SKINS = new Set(["CyberCockpit", "PrecisionDark", "PrecisionLight"]);

  const state = {
    skinManual: false,
    skin: "CyberCockpit",
    es: null,
    lockoutTimer: null,
    cpu: [],
    gpu: [],
    netRx: [],
    netTx: [],
    diskR: [],
    diskW: [],
    hover: { compute: -1, net: -1, disk: -1 },
    coreCountRendered: 0
  };

  const $ = (id) => document.getElementById(id);

  const el = {
    authShell: $("authShell"),
    cockpit: $("cockpit"),
    authForm: $("authForm"),
    tokInput: $("tokInput"),
    toggleEye: $("toggleEye"),
    btnSignIn: $("btnSignIn"),
    btnSignInText: $("btnSignInText"),
    authNotice: $("authNotice"),
    authNoticeText: $("authNoticeText"),
    btnLogout: $("btnLogout"),
    connPill: $("connPill"),
    connText: $("connText"),
    vHost: $("vHost"),
    vUptime: $("vUptime"),
    tagCpuCores: $("tagCpuCores"),
    arcCpu: $("arcCpu"),
    arcCpuInner: $("arcCpuInner"),
    vCpu: $("vCpu"),
    vCpuSub: $("vCpuSub"),
    vCpuFreq: $("vCpuFreq"),
    vCpuPower: $("vCpuPower"),
    tagVram: $("tagVram"),
    arcGpu: $("arcGpu"),
    arcVram: $("arcVram"),
    vGpu: $("vGpu"),
    vVramSub: $("vVramSub"),
    vVramDetail: $("vVramDetail"),
    vGpuPower: $("vGpuPower"),
    tagMemTotal: $("tagMemTotal"),
    arcMem: $("arcMem"),
    arcCommit: $("arcCommit"),
    vMem: $("vMem"),
    vMemSub: $("vMemSub"),
    vMemAvail: $("vMemAvail"),
    vMemCommit: $("vMemCommit"),
    tagThermalState: $("tagThermalState"),
    arcTherm: $("arcTherm"),
    arcGpuTherm: $("arcGpuTherm"),
    vTherm: $("vTherm"),
    vThermSub: $("vThermSub"),
    fanIconMain: $("fanIconMain"),
    vFanRpm: $("vFanRpm"),
    vCpuVolt: $("vCpuVolt"),
    legCpu: $("legCpu"),
    legGpu: $("legGpu"),
    tagPeakCore: $("tagPeakCore"),
    coresGrid: $("coresGrid"),
    sGpuHotspot: $("sGpuHotspot"),
    sStorageTemp: $("sStorageTemp"),
    sGpuFan: $("sGpuFan"),
    vNetRx: $("vNetRx"),
    vNetTx: $("vNetTx"),
    vNetTotal: $("vNetTotal"),
    tagDiskActive: $("tagDiskActive"),
    vDiskRead: $("vDiskRead"),
    vDiskWrite: $("vDiskWrite"),
    vMoboTemp: $("vMoboTemp"),
    vFootMeta: $("vFootMeta")
  };

  function normalizeSkin(raw) {
    if (VALID_SKINS.has(raw)) return raw;
    if (raw === "cyber") return "CyberCockpit";
    if (raw === "precision") return "PrecisionDark";
    return "CyberCockpit";
  }

  function applySkin(skin, persist) {
    const resolved = normalizeSkin(skin);
    state.skin = resolved;
    document.body.setAttribute("data-skin", resolved);
    if (persist) {
      state.skinManual = true;
      try { localStorage.setItem(SKIN_STORAGE_KEY, resolved); } catch (_) {}
    }
    document.querySelectorAll("[data-skin-pick]").forEach((btn) => {
      const active = btn.getAttribute("data-skin-pick") === resolved;
      btn.classList.toggle("active", active);
      btn.setAttribute("aria-checked", active ? "true" : "false");
    });
    redrawAllCharts();
  }

  function initSkin() {
    let saved = null;
    try { saved = localStorage.getItem(SKIN_STORAGE_KEY); } catch (_) {}
    if (saved && VALID_SKINS.has(saved)) {
      state.skinManual = true;
      applySkin(saved, false);
    } else {
      applySkin("CyberCockpit", false);
    }

    document.querySelectorAll("[data-skin-pick]").forEach((btn) => {
      btn.addEventListener("click", () => {
        applySkin(btn.getAttribute("data-skin-pick"), true);
      });
    });
  }

  function cssVar(name) {
    return getComputedStyle(document.body).getPropertyValue(name).trim();
  }

  function clamp(v, min, max) {
    if (!Number.isFinite(v)) return min;
    return Math.min(max, Math.max(min, v));
  }

  function fmtBytesPerSec(bps) {
    const v = Math.max(0, Number(bps) || 0);
    if (v >= 1073741824) return (v / 1073741824).toFixed(2) + " GB/s";
    if (v >= 1048576) return (v / 1048576).toFixed(1) + " MB/s";
    if (v >= 1024) return (v / 1024).toFixed(0) + " KB/s";
    return Math.round(v) + " B/s";
  }

  function fmtUptime(totalSec) {
    const s = Math.max(0, Math.floor(Number(totalSec) || 0));
    const d = Math.floor(s / 86400);
    const h = Math.floor((s % 86400) / 3600);
    const m = Math.floor((s % 3600) / 60);
    if (d > 0) return d + "d " + String(h).padStart(2, "0") + "h " + String(m).padStart(2, "0") + "m";
    return h + "h " + String(m).padStart(2, "0") + "m";
  }

  function setRing(circle, circ, pct) {
    const p = clamp(pct, 0, 100);
    circle.style.strokeDashoffset = (circ * (1 - p / 100)).toFixed(2);
  }

  function setConnStatus(mode, text) {
    el.connPill.className = "status-pill " + mode;
    el.connText.textContent = text;
  }

  function showNotice(kind, message) {
    el.authNotice.className = "auth-alert " + kind;
    el.authNoticeText.textContent = message;
  }

  function clearNotice() {
    el.authNotice.className = "auth-alert hidden";
    el.authNoticeText.textContent = "";
  }

  function clearLockoutTimer() {
    if (state.lockoutTimer !== null) {
      clearInterval(state.lockoutTimer);
      state.lockoutTimer = null;
    }
    el.btnSignIn.disabled = false;
    el.btnSignInText.textContent = "验证并进入监控舱";
  }

  function startRateLimitCountdown(seconds) {
    clearLockoutTimer();
    let remaining = Math.max(1, Math.ceil(Number(seconds) || 60));
    el.btnSignIn.disabled = true;
    const renderTick = () => {
      showNotice("warn", "安全限流已触发：失败次数过多，请 " + remaining + " 秒后重试。");
      el.btnSignInText.textContent = "请等待 " + remaining + "s";
    };
    renderTick();
    state.lockoutTimer = setInterval(() => {
      remaining -= 1;
      if (remaining <= 0) {
        clearLockoutTimer();
        showNotice("info", "限流窗口已恢复，可重新输入访问令牌。");
      } else {
        renderTick();
      }
    }, 1000);
  }

  function closeStream() {
    if (state.es) {
      try { state.es.close(); } catch (_) {}
      state.es = null;
    }
  }

  function showAuthScreen(noticeKind, noticeMsg) {
    closeStream();
    el.cockpit.classList.add("hidden");
    el.authShell.classList.remove("hidden");
    if (noticeKind && noticeMsg) {
      showNotice(noticeKind, noticeMsg);
    } else {
      clearNotice();
    }
    setTimeout(() => {
      if (!el.authShell.classList.contains("hidden")) {
        el.tokInput.focus();
      }
    }, 40);
  }

  function showCockpit() {
    clearLockoutTimer();
    clearNotice();
    el.authShell.classList.add("hidden");
    el.cockpit.classList.remove("hidden");
    requestAnimationFrame(() => redrawAllCharts());
  }

  function pushSample(arr, val) {
    arr.push(Number.isFinite(val) ? val : 0);
    if (arr.length > HISTORY_LEN) arr.shift();
  }

  function renderCoreMatrix(cores) {
    const list = Array.isArray(cores) ? cores.slice(0, 32) : [];
    const count = list.length;
    if (count === 0) {
      if (state.coreCountRendered !== 0) {
        el.coresGrid.innerHTML = "";
        state.coreCountRendered = 0;
      }
      el.tagPeakCore.textContent = "PEAK --";
      return;
    }

    if (state.coreCountRendered !== count) {
      el.coresGrid.innerHTML = "";
      const frag = document.createDocumentFragment();
      for (let i = 0; i < count; i++) {
        const cell = document.createElement("div");
        cell.className = "core-cell";
        const label = "C" + String(i + 1).padStart(2, "0");
        cell.innerHTML =
          '<div class="core-meta"><span>' + label + '</span><strong class="tabular" id="cv_' + i + '">0%</strong></div>' +
          '<div class="led-track"><div class="led-fill" id="cb_' + i + '" style="width:0%"></div></div>';
        frag.appendChild(cell);
      }
      el.coresGrid.appendChild(frag);
      state.coreCountRendered = count;
    }

    let peakVal = -1;
    let peakIdx = 0;
    for (let i = 0; i < count; i++) {
      const pct = clamp(Number(list[i]) || 0, 0, 100);
      if (pct > peakVal) { peakVal = pct; peakIdx = i; }
      const valEl = document.getElementById("cv_" + i);
      const barEl = document.getElementById("cb_" + i);
      if (valEl) valEl.textContent = Math.round(pct) + "%";
      if (barEl) {
        barEl.style.width = pct.toFixed(0) + "%";
        if (pct >= 85) barEl.style.background = "var(--danger)";
        else if (pct >= 60) barEl.style.background = "var(--warning)";
        else barEl.style.background = "var(--accent)";
      }
    }
    el.tagPeakCore.textContent = "PEAK C" + String(peakIdx + 1).padStart(2, "0") + " " + Math.round(peakVal) + "%";
  }

  function applySnapshot(d) {
    if (!d || typeof d !== "object") return;

    if (!state.skinManual && d.skin) {
      const mapped = normalizeSkin(d.skin);
      if (mapped !== state.skin) applySkin(mapped, false);
    }

    el.vHost.textContent = d.host || "LOCALHOST";
    el.vUptime.textContent = fmtUptime(d.uptimeSec);

    // CPU
    const cpu = clamp(Number(d.cpu) || 0, 0, 100);
    const cpuKernel = clamp(Number(d.cpuKernel) || 0, 0, 100);
    setRing(el.arcCpu, OUTER_CIRC, cpu);
    setRing(el.arcCpuInner, INNER_CIRC, cpuKernel);
    el.vCpu.textContent = cpu.toFixed(1) + "%";
    el.vCpuSub.textContent = "内核 " + cpuKernel.toFixed(1) + "%";
    el.vCpuFreq.textContent = (d.freq > 0 ? Math.round(d.freq) + " MHz" : "-- MHz");
    el.vCpuPower.textContent = (d.cpuPowerW > 0 ? d.cpuPowerW.toFixed(1) + " W" : "-- W");
    el.tagCpuCores.textContent = (d.coreCount > 0 ? d.coreCount + "T" : "--T");
    el.legCpu.textContent = cpu.toFixed(1) + "%";

    // GPU
    const gpu = clamp(Number(d.gpu) || 0, 0, 100);
    const vramPct = clamp(Number(d.vramPct) || 0, 0, 100);
    setRing(el.arcGpu, OUTER_CIRC, gpu);
    setRing(el.arcVram, INNER_CIRC, vramPct);
    el.vGpu.textContent = gpu.toFixed(1) + "%";
    el.vVramSub.textContent = "显存 " + vramPct.toFixed(0) + "%";
    el.vVramDetail.textContent = d.vramTotalGb > 0 ? d.vramUsedGb.toFixed(1) + " / " + d.vramTotalGb.toFixed(1) + " GB" : "-- GB";
    el.tagVram.textContent = d.vramTotalGb > 0 ? "VRAM " + d.vramTotalGb.toFixed(0) + "G" : "GPU";
    el.vGpuPower.textContent = (d.gpuPowerW > 0 ? d.gpuPowerW.toFixed(1) + " W" : "-- W");
    el.legGpu.textContent = gpu.toFixed(1) + "%";

    // Memory
    const memPct = clamp(Number(d.memPct) || 0, 0, 100);
    const commitPct = d.memTotalGb > 0 ? clamp((d.memCommitGb / d.memTotalGb) * 100, 0, 100) : 0;
    setRing(el.arcMem, OUTER_CIRC, memPct);
    setRing(el.arcCommit, INNER_CIRC, commitPct);
    el.vMem.textContent = memPct.toFixed(1) + "%";
    el.vMemSub.textContent = (Number(d.memUsedGb) || 0).toFixed(1) + " / " + (Number(d.memTotalGb) || 0).toFixed(1) + " GB";
    el.tagMemTotal.textContent = (Number(d.memTotalGb) || 0).toFixed(0) + " GB";
    el.vMemAvail.textContent = (Number(d.memAvailGb) || 0).toFixed(1) + " GB";
    el.vMemCommit.textContent = (Number(d.memCommitGb) || 0).toFixed(1) + " GB";

    // Thermal & Cooling
    const cpuTemp = Number(d.cpuTemp) || 0;
    const gpuTemp = Number(d.gpuTemp) || 0;
    setRing(el.arcTherm, OUTER_CIRC, cpuTemp > 0 ? clamp(cpuTemp, 0, 100) : 0);
    setRing(el.arcGpuTherm, INNER_CIRC, gpuTemp > 0 ? clamp(gpuTemp, 0, 100) : 0);
    el.vTherm.textContent = cpuTemp > 0 ? cpuTemp.toFixed(0) + " °C" : "-- °C";
    el.vThermSub.textContent = "GPU " + (gpuTemp > 0 ? gpuTemp.toFixed(0) + " °C" : "-- °C");

    if (d.overheat || cpuTemp >= 85) {
      el.vTherm.style.color = "var(--danger-bright)";
      el.arcTherm.setAttribute("stroke", "var(--danger)");
      el.tagThermalState.textContent = "HOT";
      el.tagThermalState.style.color = "var(--danger-bright)";
    } else if (cpuTemp >= 70) {
      el.vTherm.style.color = "var(--warning-bright)";
      el.arcTherm.setAttribute("stroke", "url(#grad-therm)");
      el.tagThermalState.textContent = "WARM";
      el.tagThermalState.style.color = "var(--warning-bright)";
    } else {
      el.vTherm.style.color = cpuTemp > 0 ? "var(--success-bright)" : "var(--text-secondary)";
      el.arcTherm.setAttribute("stroke", cpuTemp > 0 ? "url(#grad-mem)" : "url(#grad-therm)");
      el.tagThermalState.textContent = d.hwDegraded ? "LIMITED" : "NOMINAL";
      el.tagThermalState.style.color = "var(--text-secondary)";
    }

    const fanRpm = Number(d.fanRpm) || 0;
    el.vFanRpm.textContent = fanRpm > 0 ? Math.round(fanRpm) + " RPM" : "-- RPM";
    el.fanIconMain.classList.toggle("fan-spinning", fanRpm > 100);
    el.vCpuVolt.textContent = d.cpuVoltV > 0 ? d.cpuVoltV.toFixed(2) + " V" : "-- V";

    // Core Matrix + Sensor strip
    renderCoreMatrix(d.cores);
    el.sGpuHotspot.textContent = d.gpuHotspot > 0 ? d.gpuHotspot.toFixed(0) + " °C" : "-- °C";
    el.sStorageTemp.textContent = d.storageTemp > 0 ? d.storageTemp.toFixed(0) + " °C" : "-- °C";
    el.sGpuFan.textContent = d.gpuFanRpm > 0 ? Math.round(d.gpuFanRpm) + " RPM" : "-- RPM";

    // Network
    const rxBps = Number(d.rxBps) || 0;
    const txBps = Number(d.txBps) || 0;
    el.vNetRx.textContent = fmtBytesPerSec(rxBps);
    el.vNetTx.textContent = fmtBytesPerSec(txBps);
    el.vNetTotal.textContent = (Number(d.rxTotalGb) || 0).toFixed(2) + " / " + (Number(d.txTotalGb) || 0).toFixed(2) + " GB";

    // Disk
    const dRead = Number(d.diskReadBps) || 0;
    const dWrite = Number(d.diskWriteBps) || 0;
    el.vDiskRead.textContent = fmtBytesPerSec(dRead);
    el.vDiskWrite.textContent = fmtBytesPerSec(dWrite);
    el.tagDiskActive.textContent = "活动 " + clamp(Number(d.diskActive) || 0, 0, 100).toFixed(0) + "%";
    el.vMoboTemp.textContent = d.moboTemp > 0 ? d.moboTemp.toFixed(0) + " °C" : "-- °C";

    // History buffers
    pushSample(state.cpu, cpu);
    pushSample(state.gpu, gpu);
    pushSample(state.netRx, rxBps);
    pushSample(state.netTx, txBps);
    pushSample(state.diskR, dRead);
    pushSample(state.diskW, dWrite);

    const now = new Date();
    const hh = String(now.getHours()).padStart(2, "0");
    const mm = String(now.getMinutes()).padStart(2, "0");
    const ss = String(now.getSeconds()).padStart(2, "0");
    el.vFootMeta.textContent = "在线客户端 " + (d.clients || 1) + " | 更新时间 " + hh + ":" + mm + ":" + ss;

    redrawAllCharts();
  }

  /* ================= HiDPI BEZIER CANVAS ENGINE ================= */
  function withAlpha(color, alpha) {
    const c = color.trim();
    if (c.startsWith("#")) {
      let hex = c.slice(1);
      if (hex.length === 3) hex = hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
      const n = parseInt(hex, 16);
      return "rgba(" + ((n >> 16) & 255) + "," + ((n >> 8) & 255) + "," + (n & 255) + "," + alpha + ")";
    }
    if (c.startsWith("rgb(")) {
      return c.replace("rgb(", "rgba(").replace(")", "," + alpha + ")");
    }
    return c;
  }

  function traceSmoothPath(ctx, pts) {
    ctx.moveTo(pts[0].x, pts[0].y);
    if (pts.length === 2) {
      ctx.lineTo(pts[1].x, pts[1].y);
      return;
    }
    for (let i = 0; i < pts.length - 1; i++) {
      const p0 = pts[Math.max(0, i - 1)];
      const p1 = pts[i];
      const p2 = pts[i + 1];
      const p3 = pts[Math.min(pts.length - 1, i + 2)];
      const cp1x = p1.x + (p2.x - p0.x) / 6;
      const cp1y = p1.y + (p2.y - p0.y) / 6;
      const cp2x = p2.x - (p3.x - p1.x) / 6;
      const cp2y = p2.y - (p3.y - p1.y) / 6;
      ctx.bezierCurveTo(cp1x, cp1y, cp2x, cp2y, p2.x, p2.y);
    }
  }

  function drawDualBezierChart(cfg) {
    const canvas = $(cfg.canvasId);
    const tip = $(cfg.tipId);
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    if (rect.width < 10 || rect.height < 10) return;

    const dpr = Math.min(window.devicePixelRatio || 1, 2.5);
    const w = rect.width;
    const h = rect.height;
    if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
      canvas.width = Math.round(w * dpr);
      canvas.height = Math.round(h * dpr);
    }

    const ctx = canvas.getContext("2d");
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, w, h);

    const pad = { top: 14, right: 12, bottom: 16, left: 10 };
    const plotW = w - pad.left - pad.right;
    const plotH = h - pad.top - pad.bottom;

    const gridColor = cssVar("--grid-line") || "rgba(128,150,180,0.1)";
    const mutedColor = cssVar("--text-muted") || "#6c7a89";
    const isCyber = state.skin === "CyberCockpit";

    // Determine Y-axis max
    let yMax = cfg.fixedMax || 100;
    if (!cfg.fixedMax) {
      let peak = cfg.minCeiling || 1024;
      for (const s of cfg.series) {
        for (let i = 0; i < s.data.length; i++) {
          if (s.data[i] > peak) peak = s.data[i];
        }
      }
      yMax = peak * 1.18;
    }

    // Horizontal + vertical technical grid
    ctx.save();
    ctx.strokeStyle = gridColor;
    ctx.lineWidth = 1;
    ctx.font = "600 10px " + (cssVar("--font-hero") || "monospace");
    ctx.fillStyle = mutedColor;
    ctx.textAlign = "right";

    const hLines = 4;
    for (let i = 0; i <= hLines; i++) {
      const ratio = i / hLines;
      const y = pad.top + plotH * ratio;
      ctx.beginPath();
      ctx.setLineDash(i === hLines ? [] : [3, 4]);
      ctx.moveTo(pad.left, y);
      ctx.lineTo(w - pad.right, y);
      ctx.stroke();

      if (i === 0 || i === 2) {
        const val = yMax * (1 - ratio);
        const label = cfg.fmtY ? cfg.fmtY(val) : Math.round(val) + "%";
        ctx.fillText(label, w - pad.right - 2, y - 3);
      }
    }

    const vLines = 6;
    ctx.setLineDash([2, 6]);
    for (let i = 1; i < vLines; i++) {
      const x = pad.left + (plotW * i) / vLines;
      ctx.beginPath();
      ctx.moveTo(x, pad.top);
      ctx.lineTo(x, pad.top + plotH);
      ctx.stroke();
    }
    ctx.restore();

    const len = cfg.series[0].data.length;
    if (len < 2) {
      ctx.save();
      ctx.strokeStyle = withAlpha(cssVar(cfg.series[0].colorVar), 0.35);
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.moveTo(pad.left, pad.top + plotH);
      ctx.lineTo(pad.left + plotW, pad.top + plotH);
      ctx.stroke();
      ctx.restore();
      if (tip) tip.classList.remove("visible");
      return;
    }

    const stepX = plotW / (HISTORY_LEN - 1);
    const startOffset = HISTORY_LEN - len;

    const allPoints = cfg.series.map((s) => {
      const pts = [];
      for (let i = 0; i < s.data.length; i++) {
        const x = pad.left + (startOffset + i) * stepX;
        const norm = clamp(s.data[i] / yMax, 0, 1);
        const y = pad.top + plotH * (1 - norm);
        pts.push({ x, y, val: s.data[i] });
      }
      return { series: s, pts, color: cssVar(s.colorVar) };
    });

    // Draw filled areas & strokes
    for (const item of allPoints) {
      const { pts, color } = item;
      const grad = ctx.createLinearGradient(0, pad.top, 0, pad.top + plotH);
      grad.addColorStop(0, withAlpha(color, isCyber ? 0.34 : 0.24));
      grad.addColorStop(1, withAlpha(color, 0.0));

      ctx.save();
      ctx.beginPath();
      traceSmoothPath(ctx, pts);
      ctx.lineTo(pts[pts.length - 1].x, pad.top + plotH);
      ctx.lineTo(pts[0].x, pad.top + plotH);
      ctx.closePath();
      ctx.fillStyle = grad;
      ctx.fill();

      ctx.beginPath();
      traceSmoothPath(ctx, pts);
      ctx.strokeStyle = color;
      ctx.lineWidth = 2;
      if (isCyber) {
        ctx.shadowColor = color;
        ctx.shadowBlur = 8;
      }
      ctx.stroke();

      // Glowing leading-edge dot
      const last = pts[pts.length - 1];
      ctx.beginPath();
      ctx.arc(last.x, last.y, 3.2, 0, Math.PI * 2);
      ctx.fillStyle = color;
      ctx.fill();
      ctx.restore();
    }

    // Hover crosshair & tooltip
    const hoverIdx = state.hover[cfg.key];
    if (hoverIdx >= 0 && hoverIdx < len && tip) {
      const hx = allPoints[0].pts[hoverIdx].x;
      ctx.save();
      ctx.strokeStyle = withAlpha(cssVar("--text-primary"), 0.38);
      ctx.lineWidth = 1;
      ctx.setLineDash([3, 3]);
      ctx.beginPath();
      ctx.moveTo(hx, pad.top);
      ctx.lineTo(hx, pad.top + plotH);
      ctx.stroke();
      ctx.setLineDash([]);

      for (const item of allPoints) {
        const pt = item.pts[hoverIdx];
        ctx.beginPath();
        ctx.arc(pt.x, pt.y, 4.2, 0, Math.PI * 2);
        ctx.fillStyle = item.color;
        ctx.fill();
        ctx.strokeStyle = cssVar("--bg-void");
        ctx.lineWidth = 1.5;
        ctx.stroke();
      }
      ctx.restore();

      const ago = len - 1 - hoverIdx;
      const lines = allPoints.map((item) => {
        const v = item.pts[hoverIdx].val;
        const formatted = cfg.fmtVal ? cfg.fmtVal(v) : v.toFixed(1) + "%";
        return item.series.label + " " + formatted;
      });
      tip.textContent = (ago === 0 ? "NOW" : "-" + ago + "s") + " | " + lines.join("  ");
      tip.classList.add("visible");
    } else if (tip) {
      tip.classList.remove("visible");
    }
  }

  function redrawAllCharts() {
    if (el.cockpit.classList.contains("hidden")) return;

    drawDualBezierChart({
      key: "compute",
      canvasId: "chartCompute",
      tipId: "tipCompute",
      fixedMax: 100,
      fmtY: (v) => Math.round(v) + "%",
      fmtVal: (v) => v.toFixed(1) + "%",
      series: [
        { label: "CPU", colorVar: "--accent", data: state.cpu },
        { label: "GPU", colorVar: "--secondary", data: state.gpu }
      ]
    });

    drawDualBezierChart({
      key: "net",
      canvasId: "chartNet",
      tipId: "tipNet",
      fixedMax: null,
      minCeiling: 65536,
      fmtY: fmtBytesPerSec,
      fmtVal: fmtBytesPerSec,
      series: [
        { label: "Rx", colorVar: "--success", data: state.netRx },
        { label: "Tx", colorVar: "--warning", data: state.netTx }
      ]
    });

    drawDualBezierChart({
      key: "disk",
      canvasId: "chartDisk",
      tipId: "tipDisk",
      fixedMax: null,
      minCeiling: 1048576,
      fmtY: fmtBytesPerSec,
      fmtVal: fmtBytesPerSec,
      series: [
        { label: "Read", colorVar: "--accent", data: state.diskR },
        { label: "Write", colorVar: "--secondary", data: state.diskW }
      ]
    });
  }

  function bindChartHover(canvasId, key, dataGetter) {
    const canvas = $(canvasId);
    if (!canvas) return;
    const onMove = (ev) => {
      const arr = dataGetter();
      if (arr.length < 2) { state.hover[key] = -1; return; }
      const rect = canvas.getBoundingClientRect();
      const relX = clamp((ev.clientX - rect.left - 10) / Math.max(1, rect.width - 22), 0, 1);
      const slot = Math.round(relX * (HISTORY_LEN - 1));
      const startOffset = HISTORY_LEN - arr.length;
      const idx = clamp(slot - startOffset, 0, arr.length - 1);
      if (state.hover[key] !== idx) {
        state.hover[key] = idx;
        redrawAllCharts();
      }
    };
    canvas.addEventListener("mousemove", onMove);
    canvas.addEventListener("mouseleave", () => {
      state.hover[key] = -1;
      redrawAllCharts();
    });
  }

  /* ================= AUTH & COOKIE-BASED SSE STREAM ================= */
  function connectStream() {
    closeStream();
    setConnStatus("live", "LIVE / 1S");

    // Cookie-only SSE endpoint: NEVER pass token in URL query string
    const es = new EventSource("/api/stream");
    state.es = es;

    es.onopen = () => {
      setConnStatus("live", "LIVE / 1S");
    };

    es.onmessage = (ev) => {
      setConnStatus("live", "LIVE / 1S");
      try {
        const snapshot = JSON.parse(ev.data);
        applySnapshot(snapshot);
      } catch (_) {}
    };

    es.addEventListener("auth_revoked", (ev) => {
      let reason = "token_rotated";
      try {
        const payload = JSON.parse(ev.data);
        if (payload && payload.reason) reason = payload.reason;
      } catch (_) {}

      setConnStatus("revoked", "已吊销");
      closeStream();
      const msg = reason === "token_rotated"
        ? "访问令牌已在桌面端轮换，当前会话已安全断开。请输入新 Token 重新连接。"
        : "当前镜像会话已失效，请重新验证访问 Token。";
      showAuthScreen("warn", msg);
    });

    es.onerror = async () => {
      if (state.es !== es) return;
      setConnStatus("reconnecting", "重连中...");

      // Probe /api/snapshot to distinguish revoked cookie (401) or rate limit (429) from transient network blip
      try {
        const probe = await fetch("/api/snapshot", { credentials: "same-origin", cache: "no-store" });
        if (state.es !== es) return;
        if (probe.status === 401) {
          setConnStatus("revoked", "未授权");
          showAuthScreen("warn", "会话已失效或访问令牌已变更，请重新输入 Token。");
        } else if (probe.status === 429) {
          const retry = probe.headers.get("Retry-After") || "5";
          setConnStatus("reconnecting", "连接受限");
          showAuthScreen("warn", "服务连接受限（并发流上限或限流），请 " + retry + " 秒后重试。");
        }
      } catch (_) {
        // Network temporarily unreachable; allow EventSource native backoff reconnect
      }
    };
  }

  async function handleSignIn(ev) {
    ev.preventDefault();
    if (el.btnSignIn.disabled) return;

    const token = el.tokInput.value.trim();
    if (!token) {
      showNotice("error", "请输入访问令牌后再连接。");
      el.tokInput.focus();
      return;
    }

    el.btnSignIn.disabled = true;
    el.btnSignInText.textContent = "正在验证...";
    clearNotice();

    try {
      const resp = await fetch("/api/auth", {
        method: "POST",
        credentials: "same-origin",
        cache: "no-store",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ token })
      });

      if (resp.status === 429) {
        let retryAfter = Number(resp.headers.get("Retry-After")) || 0;
        if (!retryAfter) {
          try {
            const body = await resp.json();
            retryAfter = Number(body && body.retryAfter) || 60;
          } catch (_) { retryAfter = 60; }
        }
        startRateLimitCountdown(retryAfter);
        return;
      }

      if (!resp.ok) {
        el.btnSignIn.disabled = false;
        el.btnSignInText.textContent = "验证并进入监控舱";
        showNotice("error", "访问令牌无效，请核对 WinMon 桌面端「设置」中的当前 Token。");
        el.tokInput.select();
        return;
      }

      // Clear plaintext token from DOM immediately after cookie is issued
      el.tokInput.value = "";
      el.btnSignIn.disabled = false;
      el.btnSignInText.textContent = "验证并进入监控舱";

      // Hydrate first frame immediately, then open live SSE stream
      try {
        const snapResp = await fetch("/api/snapshot", { credentials: "same-origin", cache: "no-store" });
        if (snapResp.ok) {
          const initial = await snapResp.json();
          showCockpit();
          applySnapshot(initial);
          connectStream();
          return;
        }
      } catch (_) {}

      showCockpit();
      connectStream();
    } catch (_) {
      el.btnSignIn.disabled = false;
      el.btnSignInText.textContent = "验证并进入监控舱";
      showNotice("error", "无法连接到 WinMon WebMirror 服务，请检查网络或服务运行状态。");
    }
  }

  async function handleLogout() {
    closeStream();
    try {
      await fetch("/api/logout", { method: "POST", credentials: "same-origin", cache: "no-store" });
    } catch (_) {}
    state.cpu.length = 0;
    state.gpu.length = 0;
    state.netRx.length = 0;
    state.netTx.length = 0;
    state.diskR.length = 0;
    state.diskW.length = 0;
    showAuthScreen("info", "已安全退出当前镜像会话并清除会话凭据。");
  }

  async function bootstrap() {
    initSkin();

    el.authForm.addEventListener("submit", handleSignIn);
    el.btnLogout.addEventListener("click", handleLogout);
    el.toggleEye.addEventListener("click", () => {
      const hidden = el.tokInput.type === "password";
      el.tokInput.type = hidden ? "text" : "password";
      el.tokInput.focus();
    });

    bindChartHover("chartCompute", "compute", () => state.cpu);
    bindChartHover("chartNet", "net", () => state.netRx);
    bindChartHover("chartDisk", "disk", () => state.diskR);

    if (typeof ResizeObserver !== "undefined") {
      const ro = new ResizeObserver(() => redrawAllCharts());
      ["wrapCompute", "wrapNet", "wrapDisk"].forEach((id) => {
        const node = $(id);
        if (node) ro.observe(node);
      });
    } else {
      window.addEventListener("resize", redrawAllCharts);
    }

    // Attempt seamless cookie session resume on page reload
    try {
      const resp = await fetch("/api/snapshot", { credentials: "same-origin", cache: "no-store" });
      if (resp.ok) {
        const first = await resp.json();
        showCockpit();
        applySnapshot(first);
        connectStream();
        return;
      }
      if (resp.status === 429) {
        const retry = Number(resp.headers.get("Retry-After")) || 60;
        showAuthScreen();
        startRateLimitCountdown(retry);
        return;
      }
    } catch (_) {}

    showAuthScreen();
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", bootstrap);
  } else {
    bootstrap();
  }
})();
</script>
</body>
</html>
"""";
}
