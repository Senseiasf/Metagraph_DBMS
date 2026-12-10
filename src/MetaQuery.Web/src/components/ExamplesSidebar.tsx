import { useState } from 'react';
import type { ExampleItem } from '../api/types';
import { Issue } from './Issue';

interface Props {
  examples: ExampleItem[];
  loading: boolean;
  error: string | null;
  onSelect: (example: ExampleItem) => void;
  onReload: () => void;
}

const groupLabels = {
  selection: 'Выборки',
  navigation: 'Связи и вложенность',
  aggregates: 'Агрегаты',
  equipment: 'Оборудование',
  syntaxErrors: 'Ошибки разбора',
  validationErrors: 'Ошибки проверки',
  executionErrors: 'Ошибки выполнения',
};

type Group = keyof typeof groupLabels;

function groupOf(id: string): Group {
  if (/^err-mq[12]/.test(id)) return 'syntaxErrors';
  if (id.startsWith('err-mq3') || id === 'unknown-variable') return 'validationErrors';
  if (id.startsWith('err-')) return 'executionErrors';
  if (/^(neighbors|descendants|children)-/.test(id)) return 'navigation';
  if (id.startsWith('aggregate-')) return 'aggregates';
  if (id.startsWith('computer-') || id === 'contains-processor') return 'equipment';
  return 'selection';
}

export function ExamplesSidebar({ examples, loading, error, onSelect, onReload }: Props) {
  const [group, setGroup] = useState<Group>('selection');
  const [exampleId, setExampleId] = useState('students-course');
  const grouped: Partial<Record<Group, ExampleItem[]>> = {};
  for (const example of examples) {
    (grouped[groupOf(example.id)] ??= []).push(example);
  }
  const availableGroups = (Object.keys(groupLabels) as Group[]).filter(id => grouped[id]);
  const activeGroup = grouped[group] ? group : availableGroups[0];
  const items = grouped[activeGroup] ?? [];
  const selected = items.find(item => item.id === exampleId) ?? items[0];

  return <aside className="panel examples" aria-labelledby="examples-title">
    <h2 id="examples-title">Примеры</h2>
    {loading && <p role="status">Загружаем примеры…</p>}
    {error && <>
      <Issue title="Ошибка загрузки примеров" message={error} announce />
      <button type="button" onClick={onReload}>Обновить список</button>
    </>}
    {!loading && !error && examples.length === 0 && <p>Примеров пока нет.</p>}
    {selected && <div className="example-picker">
      <div className="example-field">
        <label htmlFor="example-group">Группа</label>
        <select id="example-group" value={activeGroup} onChange={event => {
          setGroup(event.target.value as Group);
          setExampleId('');
        }}>
          {availableGroups.map(id => <option key={id} value={id}>{groupLabels[id]}</option>)}
        </select>
      </div>
      <div className="example-field">
        <label htmlFor="example-item">Запрос</label>
        <select id="example-item" value={selected.id} title={selected.title} onChange={event => setExampleId(event.target.value)}>
          {items.map(item => <option key={item.id} value={item.id}>{item.title}</option>)}
        </select>
      </div>
      <button type="button" onClick={() => onSelect(selected)}>Загрузить пример</button>
    </div>}
  </aside>;
}
