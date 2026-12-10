import { lazy, Suspense, useEffect, useRef, useState } from 'react';
import { apiClient } from './api/client';
import { fakeApiClient } from './api/fakeApiClient';
import type { Diagnostic, ExampleItem, Parameters, QueryResponse } from './api/types';
import { DiagnosticsPanel } from './components/DiagnosticsPanel';
import { ExamplesSidebar } from './components/ExamplesSidebar';
import { Issue } from './components/Issue';
import { ParametersPanel, type ParametersPanelMode } from './components/ParametersPanel';
import { QueryTiming, ResultTable } from './components/ResultTable';

const QueryEditor = lazy(() => import('./components/QueryEditor'));
const mockMode = import.meta.env.VITE_USE_FAKE_API === 'true';
const client = mockMode ? fakeApiClient : apiClient;
const initialQuery = 'for $s in elements("Student")\nreturn { id: $s.Id, name: $s.Name }';
const noDiagnostics: Diagnostic[] = [];

function parseParameters(text: string): Parameters {
  const value: unknown = JSON.parse(text);
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    throw new Error('Введи JSON-объект, например {"course": 2}.');
  }
  const invalid = Object.entries(value).find(([, item]) => item !== null &&
    typeof item !== 'string' && typeof item !== 'boolean' &&
    !(typeof item === 'number' && Number.isFinite(item)));
  if (invalid) {
    const [name] = invalid;
    throw new Error(`У параметра ${JSON.stringify(name)} недопустимое значение. Укажи строку, число, true, false или null.`);
  }
  return value as Parameters;
}

export default function App() {
  const [query, setQuery] = useState(initialQuery);
  const [parameters, setParameters] = useState('{}');
  const [parametersPanelMode, setParametersPanelMode] = useState<ParametersPanelMode>('collapsed');
  const [examples, setExamples] = useState<ExampleItem[]>([]);
  const [examplesVersion, setExamplesVersion] = useState(0);
  const [examplesLoading, setExamplesLoading] = useState(true);
  const [examplesError, setExamplesError] = useState<string | null>(null);
  const [parameterError, setParameterError] = useState<string | null>(null);
  const [requestError, setRequestError] = useState<string | null>(null);
  const [result, setResult] = useState<QueryResponse | null>(null);
  const [selected, setSelected] = useState<Diagnostic | null>(null);
  const [running, setRunning] = useState(false);
  const [retryUntil, setRetryUntil] = useState(0);
  const activeRequest = useRef<AbortController | null>(null);
  const diagnostics = result?.diagnostics ?? noDiagnostics;

  useEffect(() => {
    const controller = new AbortController();
    setExamplesLoading(true);
    setExamplesError(null);
    client.getExamples(controller.signal)
      .then(items => { if (!controller.signal.aborted) setExamples(items); })
      .catch(error => { if (!controller.signal.aborted) setExamplesError(error.message); })
      .finally(() => { if (!controller.signal.aborted) setExamplesLoading(false); });
    return () => controller.abort();
  }, [examplesVersion]);

  useEffect(() => () => activeRequest.current?.abort(), []);

  useEffect(() => {
    if (!retryUntil) return;
    const timeout = window.setTimeout(
      () => setRetryUntil(0), Math.max(0, retryUntil - Date.now()),
    );
    return () => window.clearTimeout(timeout);
  }, [retryUntil]);

  function clearRequest() {
    activeRequest.current?.abort();
    activeRequest.current = null;
    setRunning(false);
    setResult(null);
    setSelected(null);
    setRequestError(null);
    setParameterError(null);
  }

  async function runQuery() {
    if (activeRequest.current || retryUntil > Date.now() || !query.trim()) return;
    clearRequest();

    let parsed: Parameters;
    try {
      parsed = parseParameters(parameters);
    } catch (error) {
      setParametersPanelMode(current => current === 'collapsed' ? 'manual' : current);
      setParameterError(error instanceof SyntaxError
        ? 'Проверь синтаксис JSON в параметрах запроса.'
        : (error as Error).message);
      document.getElementById('parameters')?.focus();
      return;
    }

    if (Object.keys(parsed).length === 0) setParametersPanelMode('collapsed');
    const controller = new AbortController();
    activeRequest.current = controller;
    setRunning(true);
    try {
      const response = await client.runQuery({ query, parameters: parsed }, controller.signal);
      if (controller.signal.aborted) return;
      setResult(response.result);
      if (response.result.diagnostics.some(diagnostic => diagnostic.code === 'MQ307')) {
        setParametersPanelMode(current => current === 'collapsed' ? 'manual' : current);
      }
      if (response.unavailable) {
        const seconds = response.retryAfterSeconds;
        setRequestError(seconds
          ? `Хранилище временно недоступно (503). Повтори запрос через ${seconds} с.`
          : 'Хранилище временно недоступно (503). Попробуй позже.');
        if (seconds) setRetryUntil(Date.now() + seconds * 1000);
      }
    } catch (error) {
      if (!controller.signal.aborted) setRequestError((error as Error).message);
    } finally {
      if (activeRequest.current === controller) {
        activeRequest.current = null;
        setRunning(false);
      }
    }
  }

  function selectExample(example: ExampleItem) {
    clearRequest();
    setQuery(example.query);
    setParameters(JSON.stringify(example.parameters, null, 2));
    setParametersPanelMode(Object.keys(example.parameters).length > 0 ? 'fit' : 'collapsed');
  }

  return <>
    <header className="top"><div>
      <h1>MetaQuery</h1>
      {mockMode && <p>Демонстрационный режим</p>}
    </div></header>
    <main className="workspace">
      <ExamplesSidebar examples={examples} loading={examplesLoading} error={examplesError}
        onSelect={selectExample} onReload={() => setExamplesVersion(version => version + 1)} />
      <div className="content">
        <section className="panel editor" aria-labelledby="editor-title">
          <header className="panel-heading">
            <h2 id="editor-title">Запрос</h2>
            <div className="actions">
              <kbd>Ctrl / ⌘ + Enter</kbd>
              <button className="run" disabled={running || Boolean(retryUntil) || !query.trim()}
                onClick={runQuery}>{running ? 'Выполняется…' : 'Выполнить'}</button>
            </div>
          </header>
          <Suspense fallback={<p className="notice" role="status">Загрузка редактора…</p>}>
            <QueryEditor query={query} diagnostics={diagnostics} selected={selected}
              onChange={value => { clearRequest(); setQuery(value); }} onRun={runQuery} />
          </Suspense>
        </section>
        <ParametersPanel value={parameters} error={parameterError} mode={parametersPanelMode}
          onToggle={() => setParametersPanelMode(current => current === 'collapsed' ? 'manual' : 'collapsed')}
          onChange={value => { clearRequest(); setParameters(value); }} />
        {running && <p className="notice" role="status">Выполняем запрос…</p>}
        {requestError && <Issue title="Ошибка запроса" message={requestError} announce />}
        <DiagnosticsPanel diagnostics={diagnostics} onSelect={item => setSelected({ ...item })} />
        {result?.ok && <ResultTable result={result} />}
        {result && !result.ok && <p className="notice"><QueryTiming timingsMs={result.timingsMs} />
          {' · ID запроса: '}{result.correlationId}</p>}
      </div>
    </main>
  </>;
}
