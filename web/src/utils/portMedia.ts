import type {
  DeviceBlueprint,
  PortBlueprint,
  PortCompatibilityResult,
  PortMediaType,
  SignalType,
} from '../types/broadcast';
import { SIGNAL_TYPES } from './signalPalette';
import { inferSignalTypeFromPortMedia } from './topologyLayout';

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

export function getAcceptedMediaTypes(port?: PortBlueprint | null): PortMediaType[] {
  if (!port) return ['Generic'];
  if (port.acceptedMediaTypes && port.acceptedMediaTypes.length > 0) {
    return port.acceptedMediaTypes;
  }
  return [port.mediaType];
}

export function getAllowedProtocols(port?: PortBlueprint | null): string[] {
  if (!port) return [];
  if (port.allowedProtocols && port.allowedProtocols.length > 0) {
    return port.allowedProtocols;
  }
  if (port.protocolName && port.protocolName.trim()) {
    return [port.protocolName.trim()];
  }
  return [];
}

function isControlMedia(m: PortMediaType): boolean {
  return (
    m === 'EthernetControl' ||
    m === 'Rs232' ||
    m === 'Rs422' ||
    m === 'TslUmd' ||
    m === 'Gpi' ||
    m === 'Ptp'
  );
}

export function isSignalTypeCompatibleWithPort(
  signalType: SignalType,
  port?: PortBlueprint | null,
): boolean {
  if (!port || signalType === 'Generic') return true;
  const accepted = getAcceptedMediaTypes(port);
  if (accepted.includes('Generic')) return true;
  return accepted.some((m) => {
    const inferred = inferSignalTypeFromPortMedia(m, m);
    if (inferred === signalType) return true;
    if (
      signalType === 'Audio' &&
      (inferred === 'AudioAnalog' || inferred === 'AudioAes' || inferred === 'AudioDante')
    ) {
      return true;
    }
    if (
      inferred === 'Audio' &&
      (signalType === 'AudioAnalog' || signalType === 'AudioAes' || signalType === 'AudioDante')
    ) {
      return true;
    }
    if (signalType === 'Control' && (inferred === 'Ethernet' || inferred === 'Tally')) {
      return true;
    }
    if (signalType === 'Ethernet' && inferred === 'Control') {
      return true;
    }
    return false;
  });
}

export function getCompatibleSignalTypesForPorts(
  source?: PortBlueprint | null,
  target?: PortBlueprint | null,
): SignalType[] {
  const filtered = SIGNAL_TYPES.filter(
    (s) =>
      isSignalTypeCompatibleWithPort(s, source) &&
      isSignalTypeCompatibleWithPort(s, target),
  );
  return filtered.length > 0 ? filtered : ['Generic'];
}

export function getAllowedProtocolsForEdge(
  srcBp?: DeviceBlueprint | null,
  srcPort?: PortBlueprint | null,
  dstBp?: DeviceBlueprint | null,
  dstPort?: PortBlueprint | null,
): string[] {
  const srcList = getAllowedProtocols(srcPort);
  const dstList = getAllowedProtocols(dstPort);
  if (srcList.length > 0 && dstList.length > 0) {
    const overlap = srcList.filter((sp) =>
      dstList.some((dp) => dp.toLowerCase() === sp.toLowerCase()),
    );
    return overlap.length > 0 ? overlap : srcList;
  }
  if (srcList.length > 0) return srcList;
  if (dstList.length > 0) return dstList;
  const fallback: string[] = [];
  if (srcBp?.controlProtocol) fallback.push(srcBp.controlProtocol);
  if (dstBp?.controlProtocol && !fallback.includes(dstBp.controlProtocol)) {
    fallback.push(dstBp.controlProtocol);
  }
  return fallback;
}

export function validatePortMediaPair(
  s: PortMediaType,
  t: PortMediaType,
): PortCompatibilityResult {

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

export function validatePortMediaLocal(
  source?: PortBlueprint | null,
  target?: PortBlueprint | null,
): PortCompatibilityResult {
  const srcList = getAcceptedMediaTypes(source);
  const dstList = getAcceptedMediaTypes(target);

  const score = (r: PortCompatibilityResult) =>
    r.severity === 'Ok' ? 4 : r.severity === 'Info' ? 3 : r.severity === 'Warning' ? 2 : 1;

  let best: PortCompatibilityResult | null = null;
  for (const s of srcList) {
    for (const t of dstList) {
      const candidate = validatePortMediaPair(s, t);
      if (candidate.isCompatible && candidate.severity === 'Ok') {
        best = candidate;
        break;
      }
      if (!best || score(candidate) > score(best)) {
        best = candidate;
      }
    }
    if (best?.isCompatible && best.severity === 'Ok') break;
  }

  const mediaRes = best ?? { isCompatible: true, severity: 'Ok' };
  if (!mediaRes.isCompatible) return mediaRes;

  const srcProtocols = getAllowedProtocols(source);
  const dstProtocols = getAllowedProtocols(target);
  const involvesControl = srcList.some(isControlMedia) || dstList.some(isControlMedia);
  if (involvesControl && srcProtocols.length > 0 && dstProtocols.length > 0) {
    const overlap = srcProtocols.some((sp) =>
      dstProtocols.some((dp) => dp.toLowerCase() === sp.toLowerCase()),
    );
    if (!overlap) {
      return {
        isCompatible: false,
        severity: 'Error',
        warningMessage: `Control protocol mismatch (${srcProtocols.join('/')} → ${dstProtocols.join('/')}).`,
        suggestion: 'Use a control protocol supported by both device templates.',
      };
    }
  }

  return mediaRes;
}
