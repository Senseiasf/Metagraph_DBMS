import type { Diagnostic } from '../api/types';

export function DiagnosticsPanel({ diagnostics, onSelect }: {
  diagnostics: Diagnostic[];
  onSelect: (diagnostic: Diagnostic) => void;
}) {
  if (diagnostics.length === 0) return null;
  return <section className="panel diagnostics" aria-labelledby="diagnostics-title">
    <h2 id="diagnostics-title">Диагностика</h2>
    <ul>{diagnostics.map((item, index) => {
      const label = <><strong>{item.code}</strong> {item.severity === 'error' ? 'Ошибка' : 'Предупреждение'}
        {item.start && ` · ${item.start.line}:${item.start.column}`} — {item.message}</>;
      return <li key={index}>{item.start
        ? <button onClick={() => onSelect(item)}>{label}</button>
        : label}</li>;
    })}</ul>
  </section>;
}
