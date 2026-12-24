import { describe, expect, it } from 'vitest';
import type { PortBlueprint, PortMediaType } from '../types/broadcast';
import {
  formatPortMediaLabel,
  getAllowedProtocolsForEdge,
  getCompatibleSignalTypesForPorts,
  validatePortMediaLocal,
} from './portMedia';

function makePort(mediaType: PortMediaType, direction: 'Input' | 'Output' = 'Output'): PortBlueprint {
  return { index: 0, label: 'P0', direction, mediaType };
}

describe('portMedia utilities', () => {
  it('formats labels for broadcast media types', () => {
    expect(formatPortMediaLabel('Sdi3G')).toBe('3G-SDI');
    expect(formatPortMediaLabel('Sdi6G')).toBe('6G-SDI');
    expect(formatPortMediaLabel('Sdi12G')).toBe('12G-SDI');
    expect(formatPortMediaLabel('OpticalSdi')).toBe('OPT-SDI');
    expect(formatPortMediaLabel('UsbVideo')).toBe('USB-C');
    expect(formatPortMediaLabel('FiberSt2110')).toBe('ST 2110');
    expect(formatPortMediaLabel('AcPower')).toBe('AC');
    expect(formatPortMediaLabel('Generic')).toBe('');
    expect(formatPortMediaLabel(null)).toBe('');
  });

  it('validates compatibility across SDI, Optical, ST 2110, USB, and AC Power', () => {
    expect(validatePortMediaLocal(makePort('Sdi12G'), makePort('Sdi12G', 'Input'))).toMatchObject({
      isCompatible: true,
      severity: 'Ok',
    });

    expect(validatePortMediaLocal(makePort('Generic'), makePort('Sdi3G', 'Input'))).toMatchObject({
      isCompatible: true,
      severity: 'Ok',
    });

    expect(validatePortMediaLocal(makePort('Sdi3G'), makePort('Sdi12G', 'Input'))).toMatchObject({
      isCompatible: true,
      severity: 'Info',
    });

    expect(validatePortMediaLocal(makePort('Sdi6G'), makePort('Sdi12G', 'Input'))).toMatchObject({
      isCompatible: true,
      severity: 'Info',
    });

    expect(validatePortMediaLocal(makePort('Sdi12G'), makePort('OpticalSdi', 'Input'))).toMatchObject({
      isCompatible: false,
      severity: 'Warning',
    });

    expect(validatePortMediaLocal(makePort('Sdi12G'), makePort('FiberSt2110', 'Input'))).toMatchObject({
      isCompatible: false,
      severity: 'Warning',
    });

    expect(validatePortMediaLocal(makePort('UsbVideo'), makePort('Sdi3G', 'Input'))).toMatchObject({
      isCompatible: false,
      severity: 'Error',
    });

    expect(validatePortMediaLocal(makePort('AcPower'), makePort('Sdi12G', 'Input'))).toMatchObject({
      isCompatible: false,
      severity: 'Error',
    });
  });

  it('filters signal types by acceptedMediaTypes and restricts control protocols by allowedProtocols', () => {
    const ethOut: PortBlueprint = {
      index: 0,
      label: 'CTRL OUT',
      direction: 'Output',
      mediaType: 'EthernetControl',
      allowedProtocols: ['PRTP', 'Ember+'],
    };
    const sdiIn: PortBlueprint = {
      index: 0,
      label: 'SDI IN 1',
      direction: 'Input',
      mediaType: 'Sdi3G',
      acceptedMediaTypes: ['Sdi3G', 'Sdi6G', 'Sdi12G'],
    };
    const tslCtrlIn: PortBlueprint = {
      index: 1,
      label: 'CTRL IN',
      direction: 'Input',
      mediaType: 'EthernetControl',
      allowedProtocols: ['TSL UMD'],
    };
    const prtpCtrlIn: PortBlueprint = {
      index: 2,
      label: 'PRTP IN',
      direction: 'Input',
      mediaType: 'EthernetControl',
      allowedProtocols: ['PRTP'],
    };

    // Ethernet cannot connect to SDI
    expect(validatePortMediaLocal(ethOut, sdiIn)).toMatchObject({
      isCompatible: false,
      severity: 'Error',
    });
    expect(getCompatibleSignalTypesForPorts(null, sdiIn)).not.toContain('Ethernet');
    expect(getCompatibleSignalTypesForPorts(null, sdiIn)).toContain('Sdi');

    // Control protocol mismatch (PRTP/Ember+ -> TSL UMD) is rejected
    expect(validatePortMediaLocal(ethOut, tslCtrlIn)).toMatchObject({
      isCompatible: false,
      severity: 'Error',
    });
    // Matching control protocol (PRTP) succeeds and limits assignable protocols
    expect(validatePortMediaLocal(ethOut, prtpCtrlIn)).toMatchObject({
      isCompatible: true,
      severity: 'Ok',
    });
    expect(getAllowedProtocolsForEdge(null, ethOut, null, prtpCtrlIn)).toEqual(['PRTP']);
  });
});
