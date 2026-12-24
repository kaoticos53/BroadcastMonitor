import type { SignalType } from '../types/broadcast';

export type SignalFamily = 'video' | 'audio' | 'control' | 'sync' | 'power' | 'generic';

export interface SignalTypeStyle {
  label: string;
  stroke: string;
  strokeWidth: number;
  busStrokeWidth: number;
  strokeDasharray?: string;
  family: SignalFamily;
  wirePrefix: string;
  badgeClass: string;
}

export const SIGNAL_TYPES: SignalType[] = [
  'Sdi',
  'Hdmi',
  'St2110',
  'Audio',
  'AudioAnalog',
  'AudioAes',
  'AudioDante',
  'Control',
  'Ethernet',
  'Rf',
  'Tally',
  'Reference',
  'Power',
  'Generic',
];

/**
 * High-contrast broadcast engineering signal palette designed for dark canvas (#0d1117).
 * Video: magenta / violet. Audio: green / emerald / red. Control/Net/RF: blue / cyan / light steel.
 */
export const SIGNAL_TYPE_STYLES: Record<SignalType, SignalTypeStyle> = {
  Sdi: {
    label: 'HD-SDI',
    stroke: '#e879f9',
    strokeWidth: 2,
    busStrokeWidth: 3.6,
    family: 'video',
    wirePrefix: 'HD',
    badgeClass: 'sig-badge-sdi',
  },
  Hdmi: {
    label: 'HDMI',
    stroke: '#a855f7',
    strokeWidth: 2,
    busStrokeWidth: 3.4,
    family: 'video',
    wirePrefix: 'HDMI',
    badgeClass: 'sig-badge-hdmi',
  },
  St2110: {
    label: 'ST 2110',
    stroke: '#d946ef',
    strokeWidth: 2,
    busStrokeWidth: 3.6,
    family: 'video',
    wirePrefix: 'IP',
    badgeClass: 'sig-badge-st2110',
  },
  Audio: {
    label: 'Audio',
    stroke: '#4ade80',
    strokeWidth: 1.9,
    busStrokeWidth: 3.2,
    family: 'audio',
    wirePrefix: 'AUD',
    badgeClass: 'sig-badge-audio',
  },
  AudioAnalog: {
    label: 'Analog Audio',
    stroke: '#22c55e',
    strokeWidth: 1.9,
    busStrokeWidth: 3.2,
    family: 'audio',
    wirePrefix: 'AA',
    badgeClass: 'sig-badge-audio-analog',
  },
  AudioAes: {
    label: 'AES/EBU',
    stroke: '#10b981',
    strokeWidth: 1.9,
    busStrokeWidth: 3.2,
    family: 'audio',
    wirePrefix: 'AES',
    badgeClass: 'sig-badge-audio-aes',
  },
  AudioDante: {
    label: 'Dante',
    stroke: '#f87171',
    strokeWidth: 2,
    busStrokeWidth: 3.4,
    family: 'audio',
    wirePrefix: 'DNT',
    badgeClass: 'sig-badge-audio-dante',
  },
  Control: {
    label: 'Control',
    stroke: '#60a5fa',
    strokeWidth: 1.7,
    busStrokeWidth: 3,
    strokeDasharray: '4 3',
    family: 'control',
    wirePrefix: 'CTL',
    badgeClass: 'sig-badge-control',
  },
  Ethernet: {
    label: 'Ethernet',
    stroke: '#22d3ee',
    strokeWidth: 1.9,
    busStrokeWidth: 3.4,
    family: 'control',
    wirePrefix: 'ETH',
    badgeClass: 'sig-badge-ethernet',
  },
  Rf: {
    label: 'RF',
    stroke: '#cbd5e1',
    strokeWidth: 2,
    busStrokeWidth: 3.4,
    family: 'control',
    wirePrefix: 'RF',
    badgeClass: 'sig-badge-rf',
  },
  Tally: {
    label: 'Tally',
    stroke: '#fb923c',
    strokeWidth: 1.7,
    busStrokeWidth: 3,
    strokeDasharray: '6 4',
    family: 'control',
    wirePrefix: 'TLY',
    badgeClass: 'sig-badge-tally',
  },
  Reference: {
    label: 'Ref/Sync',
    stroke: '#facc15',
    strokeWidth: 1.8,
    busStrokeWidth: 3,
    strokeDasharray: '4 4',
    family: 'sync',
    wirePrefix: 'REF',
    badgeClass: 'sig-badge-ref',
  },
  Power: {
    label: 'Power',
    stroke: '#f59e0b',
    strokeWidth: 2,
    busStrokeWidth: 3.4,
    strokeDasharray: '8 3',
    family: 'power',
    wirePrefix: 'PWR',
    badgeClass: 'sig-badge-power',
  },
  Generic: {
    label: 'Generic',
    stroke: '#94a3b8',
    strokeWidth: 1.8,
    busStrokeWidth: 3,
    family: 'generic',
    wirePrefix: 'SIG',
    badgeClass: 'sig-badge-generic',
  },
};

export function getSignalTypeStyle(signalType?: SignalType | null): SignalTypeStyle {
  return SIGNAL_TYPE_STYLES[signalType ?? 'Generic'] ?? SIGNAL_TYPE_STYLES.Generic;
}

export function formatShortSignalLabel(signalType?: SignalType | null): string {
  switch (signalType) {
    case 'Sdi':
      return 'HD-SDI';
    case 'Hdmi':
      return 'HDMI';
    case 'St2110':
      return 'ST 2110';
    case 'Audio':
      return 'Audio';
    case 'AudioAnalog':
      return 'Analog';
    case 'AudioAes':
      return 'AES';
    case 'AudioDante':
      return 'Dante';
    case 'Control':
      return 'Control';
    case 'Ethernet':
      return 'Ethernet';
    case 'Rf':
      return 'RF';
    case 'Tally':
      return 'Tally';
    case 'Reference':
      return 'Ref';
    case 'Power':
      return 'Power';
    default:
      return 'Generic';
  }
}
