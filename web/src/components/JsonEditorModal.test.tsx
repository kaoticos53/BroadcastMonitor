import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { JsonEditorModal, tokenizeJson } from './JsonEditorModal';

describe('JsonEditorModal', () => {
  it('tokenizes JSON keys, strings, numbers, booleans, and null', () => {
    const tokens = tokenizeJson('{"host":"127.0.0.1","port":9990,"ok":true,"extra":null}');
    expect(tokens.some((t) => t.type === 'key' && t.text.includes('"host"'))).toBe(true);
    expect(tokens.some((t) => t.type === 'string' && t.text === '"127.0.0.1"')).toBe(true);
    expect(tokens.some((t) => t.type === 'number' && t.text === '9990')).toBe(true);
    expect(tokens.some((t) => t.type === 'boolean' && t.text === 'true')).toBe(true);
    expect(tokens.some((t) => t.type === 'null' && t.text === 'null')).toBe(true);
  });

  it('validates invalid JSON, formats valid JSON, and applies edited output', () => {
    const onApply = vi.fn();
    const onClose = vi.fn();

    render(
      <JsonEditorModal
        open
        title="Settings JSON"
        initialValue='{"snmpPort":161}'
        onClose={onClose}
        onApply={onApply}
      />,
    );

    expect(screen.getByText('JSON válido')).toBeInTheDocument();

    const textarea = screen.getByLabelText('Contenido JSON de Settings JSON');
    fireEvent.change(textarea, { target: { value: '{invalid' } });
    expect(screen.getByText('Error de sintaxis')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Aplicar JSON' })).toBeDisabled();

    fireEvent.change(textarea, { target: { value: '{"snmpPort":1161,"snmpCommunity":"broadcast"}' } });
    expect(screen.getByText('JSON válido')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Aplicar JSON' }));
    expect(onApply).toHaveBeenCalledWith('{"snmpPort":1161,"snmpCommunity":"broadcast"}');
    expect(onClose).toHaveBeenCalled();
  });
});
