import type { ExampleItem } from '../api/types';

interface Props {
  examples: ExampleItem[];
  loading: boolean;
  error: string | null;
  onSelect: (example: ExampleItem) => void;
  onReload: () => void;
}

export function ExamplesSidebar({ examples, loading, error, onSelect, onReload }: Props) {
  return <aside className="panel examples">
    <h2>Примеры</h2>
    {loading && <p role="status">Загружаем примеры…</p>}
    {error && <><p role="alert">{error}</p><button onClick={onReload}>Обновить список</button></>}
    {!loading && !error && examples.length === 0 && <p>Примеров пока нет.</p>}
    {examples.length > 0 && <ul>
      {examples.map(example => <li key={example.id}>
        <button onClick={() => onSelect(example)}>{example.title}</button>
      </li>)}
    </ul>}
  </aside>;
}
