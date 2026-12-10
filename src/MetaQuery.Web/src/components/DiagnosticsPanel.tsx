import type { Diagnostic } from '../api/types';
import { Issue } from './Issue';

export function DiagnosticsPanel({ diagnostics, onSelect }: {
  diagnostics: Diagnostic[];
  onSelect: (diagnostic: Diagnostic) => void;
}) {
  if (diagnostics.length === 0) return null;
  return <section className="panel diagnostics" aria-labelledby="diagnostics-title">
    <h2 id="diagnostics-title">Диагностика</h2>
    <ul>{diagnostics.map((item, index) => <li key={index}>
      <Issue title={`${item.severity === 'error' ? 'Ошибка' : 'Предупреждение'} ${item.code}`}
        message={item.message} severity={item.severity}
        location={item.start ? `${item.start.line}:${item.start.column}` : undefined}
        onClick={item.start ? () => onSelect(item) : undefined} />
    </li>)}</ul>
  </section>;
}
