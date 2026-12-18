export type UserPlan = 'Free' | 'Pro';

export interface User {
  id: string;
  email: string;
  plan: UserPlan;
  createdAt: string;
}

export interface AuthResponse {
  token: string;
  expiresAt: string;
  user: User;
}

export type MonitorStatus = 'Pending' | 'Operational' | 'Degraded' | 'Down';

export interface Monitor {
  id: string;
  name: string;
  url: string;
  intervalSeconds: number;
  status: MonitorStatus;
  isPublic: boolean;
  createdAt: string;
}

export interface MonitorRequest {
  name: string;
  url: string;
  intervalSeconds: number;
  isPublic: boolean;
}

export interface UptimeBucket {
  startUtc: string;
  endUtc: string;
  uptimePercent: number | null;
  avgLatencyMs: number | null;
  checkCount: number;
}

export interface MonitorOverviewItem {
  id: string;
  name: string;
  url: string;
  intervalSeconds: number;
  status: MonitorStatus;
  isPublic: boolean;
  uptimePercent: number | null;
  avgLatencyMs: number | null;
  checkCount: number;
  lastCheckedAt: string | null;
  lastLatencyMs: number | null;
  lastSuccess: boolean | null;
  buckets: UptimeBucket[];
}

export interface MonitorOverview {
  hours: number;
  bucketCount: number;
  totalMonitors: number;
  operationalCount: number;
  degradedCount: number;
  downCount: number;
  pendingCount: number;
  uptimePercent: number | null;
  avgLatencyMs: number | null;
  lastCheckedAt: string | null;
  monitors: MonitorOverviewItem[];
}

export interface MonitorStats {
  hours: number;
  slowThresholdMs: number;
  checkCount: number;
  successCount: number;
  failureCount: number;
  uptimePercent: number | null;
  avgLatencyMs: number | null;
  avgDnsMs: number | null;
  lastCheckedAt: string | null;
  lastLatencyMs: number | null;
  lastSuccess: boolean | null;
  lastStatusCode: number | null;
  lastError: string | null;
  certificateExpiresAt: string | null;
  openIncidentCount: number;
  lastIncidentAt: string | null;
}

export interface MonitorLog {
  id: number;
  timestamp: string;
  latencyMs: number;
  statusCode: number | null;
  success: boolean;
  error: string | null;
  dnsMs: number | null;
  icmpReachable: boolean | null;
  certificateExpiresAt: string | null;
}

export interface MonitorIncident {
  id: string;
  startedAt: string;
  endedAt: string | null;
  reason: string;
  durationSeconds: number;
}

export interface MonitorDetail {
  monitor: Monitor;
  stats: MonitorStats;
  series: UptimeBucket[];
  logs: MonitorLog[];
  incidents: MonitorIncident[];
}

export interface AlertSettings {
  emailEnabled: boolean;
  accountEmail: string;
  smtpConfigured: boolean;
  discordWebhookUrl: string | null;
  slackWebhookUrl: string | null;
  updatedAt: string | null;
}

export interface UpdateAlertSettingsRequest {
  emailEnabled: boolean;
  discordWebhookUrl: string | null;
  slackWebhookUrl: string | null;
}

export type AlertChannel = 'email' | 'discord' | 'slack';

export interface AlertChannelResult {
  channel: AlertChannel | string;
  sent: boolean;
  detail: string | null;
  error: string | null;
}

export interface AlertTestResponse {
  results: AlertChannelResult[];
}

/** SignalR `monitorChecked` payload pushed only to the monitor owner's group. */
export interface MonitorCheckedEvent {
  monitorId: string;
  status: MonitorStatus;
  success: boolean;
  latencyMs: number;
  statusCode: number | null;
  error: string | null;
  checkedAt: string;
}
