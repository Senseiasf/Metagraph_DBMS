export function ParametersPanel({ value, error, onChange }: {
  value: string;
  error: string | null;
  onChange: (value: string) => void;
}) {
  return <section className="panel parameters">
    <label htmlFor="parameters">Параметры запроса <span>JSON</span></label>
    <textarea id="parameters" spellCheck={false} value={value}
      aria-invalid={Boolean(error)} aria-describedby={error ? 'parameter-error' : undefined}
      onChange={event => onChange(event.target.value)} />
    {error && <p id="parameter-error" role="alert">{error}</p>}
  </section>;
}
