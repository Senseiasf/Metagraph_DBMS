import type { QueryCell, QueryResponse } from './api/types';

function csvField(value: QueryCell) {
  if (value === null) return '';
  const text = typeof value === 'object' ? JSON.stringify(value) : String(value);
  // Spreadsheet programs can interpret text starting with these characters as formulas.
  const safe = typeof value === 'string' && /^(?:\s*[=+@-]|[\t\r\n])/.test(text) ? "'" + text : text;
  return '"' + safe.replaceAll('"', '""') + '"';
}

export function exportResult({ columns, rows }: QueryResponse, format: 'json' | 'csv') {
  const contents = format === 'json'
    ? JSON.stringify({ columns, rows }, null, 2)
    : '\uFEFF' + [columns, ...rows].map(row => row.map(csvField).join(',')).join('\r\n') + '\r\n';
  const type = format === 'json' ? 'application/json' : 'text/csv;charset=utf-8';
  const url = URL.createObjectURL(new Blob([contents], { type }));
  const link = document.createElement('a');
  link.href = url;
  link.download = `metaquery-result.${format}`;
  document.body.append(link);
  link.click();
  link.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}
