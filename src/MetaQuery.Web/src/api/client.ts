import type { ApiClient, ExampleItem, QueryResponse } from './types';

const messages: Record<number, string> = {
  400: 'Сервер отклонил запрос.',
  413: 'Запрос превышает допустимый размер.',
  422: 'В запросе найдены ошибки.',
  500: 'Внутренняя ошибка сервера.',
  503: 'Хранилище временно недоступно.',
};

async function send(path: string, init: RequestInit) {
  try {
    return await fetch(path, init);
  } catch (error) {
    if (init.signal?.aborted) throw error;
    throw new Error('Не удалось подключиться к MetaQuery API.');
  }
}

function responseError(response: Response, body: unknown) {
  const details = body as { correlationId?: string; message?: string } | null;
  const id = details?.correlationId ?? response.headers.get('X-Request-Id');
  const message = messages[response.status] ?? `Ошибка HTTP ${response.status}.`;
  const detail = response.status === 400 || response.status === 413 ? details?.message : null;
  return new Error([message, detail, id && `ID запроса: ${id}`].filter(Boolean).join(' '));
}

export const apiClient: ApiClient = {
  async getExamples(signal) {
    const response = await send('/api/v1/examples', { signal });
    const body = await response.json().catch(() => null);
    if (!response.ok) throw responseError(response, body);
    if (!Array.isArray(body)) throw new Error('Сервер вернул некорректный список примеров.');
    return body as ExampleItem[];
  },

  async runQuery(request, signal) {
    const response = await send('/api/v1/query', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
      signal,
    });
    const body = await response.json().catch(() => null);
    if (![200, 422, 503].includes(response.status)) throw responseError(response, body);
    if (!body || typeof body.ok !== 'boolean' || !Array.isArray(body.diagnostics) ||
        !Array.isArray(body.rows) || !Array.isArray(body.columns) || !body.timingsMs) {
      if (!response.ok) throw responseError(response, body);
      throw new Error('Сервер вернул некорректный результат запроса.');
    }

    const retryAfter = Number(response.headers.get('Retry-After'));
    return {
      result: body as QueryResponse,
      unavailable: response.status === 503,
      retryAfterSeconds: Number.isSafeInteger(retryAfter) && retryAfter > 0 ? retryAfter : undefined,
    };
  },
};
