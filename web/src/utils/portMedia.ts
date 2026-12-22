import type { PortBlueprint, PortCompatibilityResult, PortMediaType } from '../types/broadcast';

export function formatPortMediaLabel(media?: PortMediaType | null): string {
  switch (media) {
    case 'Sdi3G':
      return '3G-SDI';
    case 'Sdi6G':
      return '6G-SDI';
    case 'Sdi12G':
      return '12G-SDI';
    case 'OpticalSdi':
      return 'OPT-SDI';
    case 'UsbVideo':
      return 'USB-C';
    case 'FiberSt2110':
      return 'ST 2110';
    case 'AesAudio':
      return 'AES';
    case 'Madi':
      return 'MADI';
    case 'Dante':
      return 'Dante';
    case 'TslUmd':
      return 'TSL';
    case 'Gpi':
      return 'GPI';
    case 'Genlock':
      return 'GLK';
    case 'Ptp':
      return 'PTP';
    case 'EthernetControl':
      return 'ETH';
    case 'Rs232':
      return 'RS232';
    case 'Rs422':
      return 'RS422';
    case 'AcPower':
      return 'AC';
    default:
      return '';
  }
}

export function validatePortMediaLocal(
  source?: PortBlueprint | null,
  target?: PortBlueprint | null,
): PortCompatibilityResult {
  const s = source?.mediaType ?? 'Generic';
  const t = target?.mediaType ?? 'Generic';

  if (s === 'Generic' || t === 'Generic' || s === t) {
    return { isCompatible: true, severity: 'Ok' };
  }

  const isSdi = (m: PortMediaType) => m === 'Sdi3G' || m === 'Sdi6G' || m === 'Sdi12G';
  const isAudio = (m: PortMediaType) => m === 'AesAudio' || m === 'Madi' || m === 'Dante';

  if (isSdi(s) && isSdi(t)) {
    return {
      isCompatible: true,
      severity: 'Info',
      warningMessage: `SDI bandwidth mismatch (${formatPortMediaLabel(s)} → ${formatPortMediaLabel(t)}).`,
      suggestion: 'Verify both endpoints support format auto-negotiation or down/up-conversion.',
    };
  }

  if ((isSdi(s) && t === 'OpticalSdi') || (s === 'OpticalSdi' && isSdi(t))) {
    return {
      isCompatible: false,
      severity: 'Warning',
      warningMessage: 'Optical SDI and electrical coaxial SDI require optical-to-electrical conversion.',
      suggestion: 'Insert an Optical-to-SDI transceiver/converter.',
    };
  }

  if ((isSdi(s) && t === 'FiberSt2110') || (s === 'FiberSt2110' && isSdi(t))) {
    return {
      isCompatible: false,
      severity: 'Warning',
      warningMessage: `Direct ${formatPortMediaLabel(s)} ↔ ${formatPortMediaLabel(t)} link requires conversion.`,
      suggestion: 'Insert an SDI-to-IP Gateway (NMOS ST 2110) between these ports.',
    };
  }

  if (isAudio(s) && isAudio(t)) {
    return {
      isCompatible: false,
      severity: 'Warning',
      warningMessage: `Audio format mismatch (${formatPortMediaLabel(s)} → ${formatPortMediaLabel(t)}).`,
      suggestion: 'Use an audio embedder/converter between these ports.',
    };
  }

  if ((s === 'Genlock' && t === 'Ptp') || (s === 'Ptp' && t === 'Genlock')) {
    return {
      isCompatible: false,
      severity: 'Warning',
      warningMessage: 'Analog Genlock and IEEE 1588 PTP require a sync bridge.',
      suggestion: 'Route through an SPG/PTP master clock generator.',
    };
  }

  if ((s === 'Rs232' && t === 'Rs422') || (s === 'Rs422' && t === 'Rs232')) {
    return {
      isCompatible: false,
      severity: 'Warning',
      warningMessage: 'Serial electrical standard mismatch (RS-232 vs RS-422).',
      suggestion: 'Use an RS-232/RS-422 converter.',
    };
  }

  if (s === 'AcPower' || t === 'AcPower') {
    return {
      isCompatible: false,
      severity: 'Error',
      warningMessage: 'Cannot connect AC Power to a signal or control port.',
      suggestion: 'Connect AC Power outputs only to device power inputs.',
    };
  }

  return {
    isCompatible: false,
    severity: 'Error',
    warningMessage: `Incompatible port media: ${formatPortMediaLabel(s) || s} → ${formatPortMediaLabel(t) || t}.`,
    suggestion: 'Check port protocols or use an appropriate interface converter.',
  };
}
