import type { QueryResponse } from '../api/types';
import { exportResult } from '../export';

const duration = new Intl.NumberFormat('ru', { maximumFractionDigits: 3 });

export function QueryTiming({ timingsMs }: Pick<QueryResponse, 'timingsMs'>) {
  return <span>Время выполнения {duration.format(timingsMs.totalMs)} мс</span>;
}

export function ResultTable({ result }: { result: QueryResponse }) {
  return <section className="panel result" aria-labelledby="result-title">
    <header className="panel-heading">
      <div>
        <h2 id="result-title">Результат</h2>
        <p role="status">Строк: {result.rows.length} · <QueryTiming timingsMs={result.timingsMs} /></p>
      </div>
      <div className="actions">
        <button onClick={() => exportResult(result, 'json')}>Скачать JSON</button>
        <button onClick={() => exportResult(result, 'csv')}>Скачать CSV</button>
      </div>
    </header>
    {result.rows.length === 0 && <p className="empty">Запрос не вернул строк.</p>}
    {result.columns.length > 0 && <div className="table-scroll" tabIndex={0} aria-label="Таблица результатов">
      <table>
        <thead><tr>{result.columns.map((column, i) => <th key={i} scope="col">{column}</th>)}</tr></thead>
        <tbody>{result.rows.map((row, i) => <tr key={i}>
          {row.map((cell, j) => <td key={j}>{cell === null
            ? <em>null</em>
            : typeof cell === 'object' ? <code>{JSON.stringify(cell)}</code> : String(cell)}</td>)}
        </tr>)}</tbody>
      </table>
    </div>}
  </section>;
}
