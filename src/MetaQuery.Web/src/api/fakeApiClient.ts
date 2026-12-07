import type { ApiClient, ExampleItem } from './types';

const examples: ExampleItem[] = [{
  id: 'students-course',
  title: 'Студенты по курсу',
  query: 'declare variable $course external;\n\nfor $s in elements("Student")\nwhere $s.Course = $course\nreturn { id: $s.Id, name: $s.Name }',
  parameters: { course: 2 },
}];

export const fakeApiClient: ApiClient = {
  async getExamples() {
    return examples;
  },
  async runQuery() {
    return {
      unavailable: false,
      result: {
        ok: true,
        correlationId: 'local-demo',
        columns: ['id', 'name'],
        rows: [['s-1', 'Анна'], ['s-2', 'Иван']],
        diagnostics: [],
        timingsMs: { totalMs: 1.4, lexParseMs: 0.3, semanticPlanMs: 0.3, executionMs: 0.8 },
      },
    };
  },
};
