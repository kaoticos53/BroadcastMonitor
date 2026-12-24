import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { DrcReportDrawer } from './DrcReportDrawer';
import type { TopologyDrcReport } from '../../types/broadcast';

const mockReport: TopologyDrcReport = {
  errorCount: 1,
  warningCount: 1,
  infoCount: 0,
  generatedAt: '2026-12-24T00:00:00Z',
  findings: [
    {
      ruleCode: 'INCOMPATIBLE_LINK',
      severity: 'Error',
      topologyId: 'rack-1',
      topologyName: 'Rack 1',
      message: 'Incompatible port media: Ethernet Control → 3G-SDI.',
      edgeId: 'e-bad',
    },
    {
      ruleCode: 'BOUNDARY_MISMATCH',
      severity: 'Warning',
      topologyId: 'default',
      topologyName: 'Estudio',
      message: 'Boundary pin sin conector Off-Page.',
      nodeId: 'sub-1',
    },
  ],
};

describe('DrcReportDrawer', () => {
  it('filters findings by severity and navigates on click', () => {
    const onNavigate = vi.fn();
    render(
      <DrcReportDrawer
        open
        loading={false}
        report={mockReport}
        error={null}
        onRefresh={vi.fn()}
        onClose={vi.fn()}
        onNavigateFinding={onNavigate}
      />,
    );

    expect(screen.getByText('1 Errores')).toBeInTheDocument();
    expect(screen.getByText('1 Avisos')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Error' }));
    expect(screen.getByText(/Ethernet Control → 3G-SDI/i)).toBeInTheDocument();
    expect(screen.queryByText(/Boundary pin sin conector/i)).not.toBeInTheDocument();

    fireEvent.click(screen.getByText(/Ethernet Control → 3G-SDI/i));
    expect(onNavigate).toHaveBeenCalledWith(mockReport.findings[0]);
  });
});
