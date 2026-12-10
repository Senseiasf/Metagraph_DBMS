import { useEffect, useRef } from 'react';
import { Issue } from './Issue';

export type ParametersPanelMode = 'collapsed' | 'fit' | 'manual';

interface Props {
  value: string;
  error: string | null;
  mode: ParametersPanelMode;
  onToggle: () => void;
  onChange: (value: string) => void;
}

export function ParametersPanel({ value, error, mode, onToggle, onChange }: Props) {
  const input = useRef<HTMLTextAreaElement>(null);
  const expanded = mode !== 'collapsed';
  const rows = Math.max(mode === 'manual' ? 5 : 1, value.split('\n').length);

  useEffect(() => {
    if (expanded && error) input.current?.focus();
  }, [expanded, error]);

  return <section className="panel parameters" aria-labelledby="parameters-toggle">
    <h2>
      <button type="button" id="parameters-toggle" className="parameters-toggle"
        aria-expanded={expanded} aria-controls="parameters-content" onClick={onToggle}>
        <span>Параметры запроса <span className="parameters-format">JSON</span></span>
        <span className="parameters-chevron" aria-hidden="true" />
      </button>
    </h2>
    <div id="parameters-content" className="parameters-content" hidden={!expanded}>
      <textarea id="parameters" ref={input} spellCheck={false} value={value} rows={rows}
        data-manual={mode === 'manual'} aria-labelledby="parameters-toggle"
        aria-invalid={Boolean(error)} aria-describedby={error ? 'parameter-error' : undefined}
        onChange={event => onChange(event.target.value)} />
      {error && <Issue id="parameter-error" title="Ошибка параметров" message={error} announce />}
    </div>
  </section>;
}
