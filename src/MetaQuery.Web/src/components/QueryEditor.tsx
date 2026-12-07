import Editor, { loader } from '@monaco-editor/react';
import * as monaco from 'monaco-editor/esm/vs/editor/editor.api';
import EditorWorker from 'monaco-editor/esm/vs/editor/editor.worker?worker';
import { useEffect, useRef, useState } from 'react';
import type { Diagnostic } from '../api/types';

window.MonacoEnvironment = { getWorker: () => new EditorWorker() };
loader.config({ monaco });

interface Props {
  query: string;
  diagnostics: Diagnostic[];
  selected: Diagnostic | null;
  onChange: (value: string) => void;
  onRun: () => void;
}

export default function QueryEditor({ query, diagnostics, selected, onChange, onRun }: Props) {
  const [editor, setEditor] = useState<monaco.editor.IStandaloneCodeEditor>();
  const run = useRef(onRun);
  useEffect(() => { run.current = onRun; }, [onRun]);

  useEffect(() => {
    const model = editor?.getModel();
    if (!model) return;
    monaco.editor.setModelMarkers(model, 'metaquery', diagnostics.flatMap(item => {
      if (!item.start || !item.end) return [];
      return [{
        ...model.validateRange(new monaco.Range(
          item.start.line, item.start.column, item.end.line, item.end.column,
        )),
        severity: item.severity === 'error' ? monaco.MarkerSeverity.Error : monaco.MarkerSeverity.Warning,
        code: item.code,
        message: item.message,
      }];
    }));
  }, [editor, diagnostics, query]);

  function goTo(diagnostic: Diagnostic) {
    if (!editor || !diagnostic.start) return;
    const position = editor.getModel()?.validatePosition({
      lineNumber: diagnostic.start.line,
      column: diagnostic.start.column,
    });
    if (!position) return;
    editor.setPosition(position);
    editor.revealPositionInCenter(position);
    editor.focus();
  }

  useEffect(() => {
    if (selected) goTo(selected);
  }, [editor, selected]);

  return <Editor
    height="310px"
    language="plaintext"
    theme="vs-dark"
    value={query}
    loading="Загрузка редактора…"
    onChange={value => onChange(value ?? '')}
    onMount={instance => {
      instance.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, () => run.current());
      setEditor(instance);
    }}
    options={{
      ariaLabel: 'Запрос MetaQuery',
      automaticLayout: true,
      minimap: { enabled: false },
      fontSize: 14,
      padding: { top: 14, bottom: 14 },
      scrollBeyondLastLine: false,
      wordWrap: 'on',
    }}
  />;
}
