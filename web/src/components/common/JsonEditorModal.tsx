import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';

interface JsonEditorModalProps {
  open: boolean;
  title: string;
  initialValue: string;
  onClose: () => void;
  onApply: (nextValue: string) => void;
}

interface JsonToken {
  type: 'key' | 'string' | 'number' | 'boolean' | 'null' | 'punct' | 'plain';
  text: string;
}

const TOKEN_REGEX =
  /("(?:\\u[a-fA-F0-9]{4}|\\[^u]|[^\\"])*"(\s*:)?|\b(?:true|false|null)\b|-?\d+(?:\.\d*)?(?:[eE][+\-]?\d+)?|[{}\[\],:])/g;

export function tokenizeJson(source: string): JsonToken[] {
  const tokens: JsonToken[] = [];
  let lastIndex = 0;

  for (const match of source.matchAll(TOKEN_REGEX)) {
    const idx = match.index ?? 0;
    if (idx > lastIndex) {
      tokens.push({ type: 'plain', text: source.slice(lastIndex, idx) });
    }

    const raw = match[0];
    let type: JsonToken['type'] = 'plain';
    if (raw.startsWith('"')) {
      type = match[2] ? 'key' : 'string';
    } else if (raw === 'true' || raw === 'false') {
      type = 'boolean';
    } else if (raw === 'null') {
      type = 'null';
    } else if (/^[{}\[\],:]$/.test(raw)) {
      type = 'punct';
    } else {
      type = 'number';
    }

    tokens.push({ type, text: raw });
    lastIndex = idx + raw.length;
  }

  if (lastIndex < source.length) {
    tokens.push({ type: 'plain', text: source.slice(lastIndex) });
  }

  return tokens;
}

function tryFormatJson(raw: string): string {
  const trimmed = raw.trim();
  if (!trimmed) return '';
  try {
    return JSON.stringify(JSON.parse(trimmed), null, 2);
  } catch {
    return raw;
  }
}

export function JsonEditorModal({
  open,
  title,
  initialValue,
  onClose,
  onApply,
}: JsonEditorModalProps) {
  const [text, setText] = useState('');
  const textareaRef = useRef<HTMLTextAreaElement | null>(null);
  const preRef = useRef<HTMLPreElement | null>(null);
  const gutterRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (open) {
      setText(tryFormatJson(initialValue));
    }
  }, [open, initialValue]);

  const validation = useMemo(() => {
    const trimmed = text.trim();
    if (!trimmed) {
      return { valid: true, error: null as string | null };
    }
    try {
      JSON.parse(trimmed);
      return { valid: true, error: null as string | null };
    } catch (err) {
      return {
        valid: false,
        error: err instanceof Error ? err.message : String(err),
      };
    }
  }, [text]);

  const tokens = useMemo(() => tokenizeJson(text), [text]);
  const lineCount = useMemo(() => Math.max(1, text.split('\n').length), [text]);

  if (!open) return null;

  const syncScroll = () => {
    const ta = textareaRef.current;
    if (!ta) return;
    if (preRef.current) {
      preRef.current.scrollTop = ta.scrollTop;
      preRef.current.scrollLeft = ta.scrollLeft;
    }
    if (gutterRef.current) {
      gutterRef.current.scrollTop = ta.scrollTop;
    }
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Tab') {
      e.preventDefault();
      const ta = e.currentTarget;
      const start = ta.selectionStart;
      const end = ta.selectionEnd;
      const next = `${text.slice(0, start)}  ${text.slice(end)}`;
      setText(next);
      window.requestAnimationFrame(() => {
        ta.selectionStart = ta.selectionEnd = start + 2;
      });
    } else if ((e.ctrlKey || e.metaKey) && e.key === 'Enter' && validation.valid) {
      e.preventDefault();
      onApply(text.trim());
      onClose();
    }
  };

  const handleFormat = () => {
    if (!text.trim()) return;
    try {
      setText(JSON.stringify(JSON.parse(text), null, 2));
    } catch {
      // Keep invalid text for user to fix
    }
  };

  const handleMinify = () => {
    if (!text.trim()) return;
    try {
      setText(JSON.stringify(JSON.parse(text)));
    } catch {
      // Keep invalid text
    }
  };

  return (
    <div
      className="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label={`Editor JSON: ${title}`}
    >
      <div className="modal-card json-editor-modal">
        <div className="catalog-editor-header">
          <div>
            <h2>{title}</h2>
            <p className="muted-xs">
              Editor JSON con resaltado de sintaxis · <kbd>Tab</kbd> indenta 2 espacios · <kbd>Ctrl+Enter</kbd> aplica.
            </p>
          </div>
          <div style={{ display: 'flex', gap: '0.4rem', alignItems: 'center' }}>
            <span className={`badge ${validation.valid ? 'badge-info' : 'badge-critical'}`}>
              {validation.valid ? 'JSON válido' : 'Error de sintaxis'}
            </span>
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
              Cerrar
            </button>
          </div>
        </div>

        <div className="json-editor-toolbar">
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={!validation.valid || !text.trim()}
            onClick={handleFormat}
          >
            Formatear (Pretty)
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            disabled={!validation.valid || !text.trim()}
            onClick={handleMinify}
          >
            Minificar
          </button>
          <button
            type="button"
            className="btn btn-secondary btn-xs"
            onClick={() => setText('{}')}
          >
            Limpiar {'{}'}
          </button>
        </div>

        {!validation.valid && validation.error && (
          <p className="inline-error" style={{ margin: 0 }}>
            {validation.error}
          </p>
        )}

        <div className="json-editor-surface">
          <div ref={gutterRef} className="json-editor-gutter mono" aria-hidden="true">
            {Array.from({ length: lineCount }, (_, i) => (
              <div key={i}>{i + 1}</div>
            ))}
          </div>
          <div className="json-editor-code-wrap">
            <pre ref={preRef} className="json-editor-highlight mono" aria-hidden="true">
              {tokens.map((tok, i) => (
                <span key={i} className={`json-tok-${tok.type}`}>
                  {tok.text}
                </span>
              ))}
              {text.endsWith('\n') ? ' ' : ''}
            </pre>
            <textarea
              ref={textareaRef}
              className="json-editor-textarea mono"
              spellCheck={false}
              autoFocus
              aria-label={`Contenido JSON de ${title}`}
              value={text}
              onChange={(e) => setText(e.target.value)}
              onScroll={syncScroll}
              onKeyDown={handleKeyDown}
            />
          </div>
        </div>

        <div className="catalog-editor-footer">
          <div style={{ display: 'flex', gap: '0.5rem' }}>
            <button
              type="button"
              className="btn btn-primary btn-sm"
              disabled={!validation.valid}
              onClick={() => {
                onApply(text.trim());
                onClose();
              }}
            >
              Aplicar JSON
            </button>
            <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>
              Cancelar
            </button>
          </div>
          <span className="muted-xs mono">{lineCount} líneas · {text.length} caracteres</span>
        </div>
      </div>
    </div>
  );
}
