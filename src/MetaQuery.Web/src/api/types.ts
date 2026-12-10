export type Scalar = string | number | boolean | null;
export type Parameters = Record<string, Scalar>;
export type QueryCell = Scalar | { [key: string]: QueryCell };

export interface QueryRequest {
  query: string;
  parameters?: Parameters;
}

export interface Position {
  line: number;
  column: number;
}

export interface Diagnostic {
  code: string;
  severity: 'error' | 'warning';
  message: string;
  start: Position | null;
  end: Position | null;
}

export interface QueryResponse {
  ok: boolean;
  correlationId: string;
  columns: string[];
  rows: QueryCell[][];
  diagnostics: Diagnostic[];
  timingsMs: {
    totalMs: number;
    lexParseMs: number;
    semanticPlanMs: number;
    executionMs: number;
  };
}

export interface ExampleItem {
  id: string;
  title: string;
  query: string;
  parameters: Parameters;
}

export interface ApiClient {
  getExamples(signal?: AbortSignal): Promise<ExampleItem[]>;
  runQuery(request: QueryRequest, signal?: AbortSignal): Promise<{
    result: QueryResponse;
    unavailable: boolean;
    retryAfterSeconds?: number;
  }>;
}
