# MetaQuery: справочник по REST API и подключению модуля

Документ для разработчиков других модулей платформы (веб-портал, модуль отчётов, LLM-агенты, Python SDK). Основа: `docs/api/openapi.json` (OpenAPI 3.1, версия контракта `0.1.0`) и раздел 2.4 `docs/02_ARCHITECTURE.md`. Язык запросов описан в `docs/04_LANGUAGE_SPEC.md`.

## 1. Обзор способов интеграции

MetaQuery — функциональный модуль платформы: он принимает текст запроса на языке MetaQuery v0.1, исполняет его над метаграфом через порт `IGraphRepository` и возвращает таблицу результата или список диагностик. Есть два публичных входа:

| Способ | Для кого | Контракт |
| :--- | :--- | :--- |
| **REST + OpenAPI** (`POST /api/v1/query`) | веб-портал, API Gateway, Python SDK, любые не-.NET клиенты | `docs/api/openapi.json`; живая копия отдаётся сервисом на `GET /openapi/v1.json` |
| **.NET-интерфейс `IMetaQueryEngine`** | модули платформы на .NET: отчёты, LLM-агенты | `MetaQuery.Core` (`EngineContracts.fs`) |

Оба входа используют одни и те же плоские DTO (`QueryRequestDto`, `QueryResponseDto`, `DiagnosticDto`, `PositionDto`, `TimingsDto`) — без F#-размеченных объединений и `option`, поэтому `System.Text.Json` сериализует их стандартно, а C#/TypeScript-клиенты можно генерировать из OpenAPI.

Базовый адрес: `servers[0].url = "/"`, то есть пути отсчитываются от корня текущего сервера. В примерах ниже используется `http://localhost:8080` (порт из `docker-compose.yml`).

## 2. Эндпоинты

| Метод и путь | `operationId` | Назначение |
| :--- | :--- | :--- |
| `POST /api/v1/query` | `executeQuery` | выполнить запрос |
| `GET /api/v1/examples` | `getExamples` | список готовых примеров |
| `GET /health/live` | `getLiveness` | процесс запущен |
| `GET /health/ready` | `getReadiness` | доступно хранилище (`IGraphRepository`) |
| `GET /openapi/v1.json` | `getOpenApiSpec` | спецификация OpenAPI 3.1 |

Дополнительно по пути `/` раздаётся статика веб-песочницы (не часть контракта OpenAPI).

### 2.1. Заголовок `X-Request-Id`

Эндпоинты `POST /api/v1/query` и `GET /api/v1/examples` принимают необязательный заголовок запроса `X-Request-Id` (строка, не длиннее 128 символов) — клиентский идентификатор корреляции. Во всех ответах этих эндпоинтов возвращается заголовок `X-Request-Id` со значением `correlationId`. Тот же идентификатор приходит в поле `correlationId` тела ответа; по нему ищутся записи в логах сервиса.

### 2.2. `POST /api/v1/query` — выполнить запрос

Принимает текст запроса и словарь внешних параметров (`declare variable $x external;`). Заголовок `Content-Type: application/json`.

**Тело запроса (`QueryRequestDto`)**

| Поле | Тип | Обязательное | Ограничения |
| :--- | :--- | :---: | :--- |
| `query` | `string` | да | длина от 1 до 20 000 символов (`MaxQueryChars`) |
| `parameters` | `object` | нет (по умолчанию `{}`) | не более 32 записей (`MaxParameters`); значения — скаляры (`ScalarValue`, см. раздел 4) |

Лишние поля в теле недопустимы (`additionalProperties: false`). Максимальный размер тела — 65 536 байт (`MaxRequestBodyBytes`).

Пример тела:

```json
{
  "query": "for $s in elements(\"Student\")\nwhere $s.Course = 2\nreturn { id: $s.Id, name: $s.Name }",
  "parameters": {}
}
```

**Ответ (`QueryResponseDto`)** — одна и та же схема для `200`, `422` и `503`:

| Поле | Тип | Описание |
| :--- | :--- | :--- |
| `ok` | `boolean` | `true` — запрос выполнен без диагностик уровня `error` |
| `correlationId` | `string` | идентификатор корреляции запроса |
| `columns` | `string[]` | имена колонок результата |
| `rows` | массив строк | каждая строка — массив значений ячеек (`QueryCellValue`: скаляр или вложенный объект) в порядке `columns` |
| `diagnostics` | `DiagnosticDto[]` | диагностические сообщения |
| `timingsMs` | `TimingsDto` | тайминги этапов в миллисекундах |

`DiagnosticDto`:

| Поле | Тип | Описание |
| :--- | :--- | :--- |
| `code` | `string` | код `MQ100–MQ900` (шаблон `^MQ[1-9][0-9]{2}$`) |
| `severity` | `string` | `error` или `warning` |
| `message` | `string` | человекочитаемое описание |
| `start`, `end` | `PositionDto` или `null` | позиции в тексте запроса; `null`, если позиция неприменима |

`PositionDto`: `line` и `column` — целые от 1; колонка считается в кодовых единицах UTF-16.

`TimingsDto`: `totalMs`, `lexParseMs`, `semanticPlanMs`, `executionMs` — числа `double` не меньше 0.

**Пример успешного ответа `200`**

```json
{
  "ok": true,
  "correlationId": "req-01941234-abcd-7000-8000-000000000001",
  "columns": ["id", "name"],
  "rows": [
    ["s-1", "Иванов"],
    ["s-4", "Кузнецова"]
  ],
  "diagnostics": [],
  "timingsMs": {
    "totalMs": 3.42,
    "lexParseMs": 0.85,
    "semanticPlanMs": 0.41,
    "executionMs": 2.16
  }
}
```

Статус `200` возвращается и при нуле найденных строк (`rows: []`).

**Пример ответа с диагностикой `422`** (семантическая ошибка `MQ300` — переменная не объявлена):

```json
{
  "ok": false,
  "correlationId": "req-01941234-abcd-7000-8000-000000000004",
  "columns": [],
  "rows": [],
  "diagnostics": [
    {
      "code": "MQ300",
      "severity": "error",
      "message": "Variable '$c' is not declared.",
      "start": { "line": 2, "column": 7 },
      "end": { "line": 2, "column": 9 }
    }
  ],
  "timingsMs": {
    "totalMs": 1.15,
    "lexParseMs": 0.72,
    "semanticPlanMs": 0.43,
    "executionMs": 0.0
  }
}
```

Любая диагностика останавливает конвейер: при `ok: false` таблица результата пуста.

**Пример ответа `503`** (хранилище недоступно, `MQ500`; позиции отсутствуют, поэтому `start` и `end` равны `null`):

```json
{
  "ok": false,
  "correlationId": "req-01941234-abcd-7000-8000-000000000005",
  "columns": [],
  "rows": [],
  "diagnostics": [
    {
      "code": "MQ500",
      "severity": "error",
      "message": "Graph repository is unavailable.",
      "start": null,
      "end": null
    }
  ],
  "timingsMs": {
    "totalMs": 5002.1,
    "lexParseMs": 0.9,
    "semanticPlanMs": 0.35,
    "executionMs": 5000.85
  }
}
```

Ответ `503` обязательно содержит заголовок `Retry-After` — целое число секунд, не меньше 1 (сервис возвращает `5`).

### 2.3. `GET /api/v1/examples` — список примеров

Возвращает набор демонстрационных запросов с предзаполненными параметрами; используется веб-песочницей. Примеры хранятся в `examples/queries/*.mq`, параметры — в необязательных файлах `<имя>.params.json`. Если файла параметров нет, поле `parameters` равно `{}`. В список попадают только файлы `*.mq` из корня каталога `examples/queries/` (вложенные папки, например `drafts/`, не читаются), порядок — по имени файла. `id` равен имени файла без расширения, а `title` сервис формирует из `id` автоматически (например, `students-course` → `Students Course`), поэтому заголовок в примере ниже из снимка OpenAPI может отличаться от реального.

Ответ `200` — массив `ExampleDto`:

| Поле | Тип | Описание |
| :--- | :--- | :--- |
| `id` | `string` | идентификатор примера |
| `title` | `string` | заголовок |
| `query` | `string` | текст запроса |
| `parameters` | `object` | значения внешних параметров (скаляры) |

```json
[
  {
    "id": "students-course",
    "title": "Студенты второго курса",
    "query": "for $s in elements(\"Student\")\nwhere $s.Course = 2\nreturn { id: $s.Id, name: $s.Name }",
    "parameters": {}
  }
]
```

Ответ `500` — внутренняя ошибка чтения списка; тело `InternalErrorDto` (только `correlationId`).

### 2.4. `GET /health/live` — живость процесса

Подтверждает, что HTTP-процесс запущен. Ответ `200`:

```json
{ "status": "live" }
```

### 2.5. `GET /health/ready` — готовность сервиса и хранилища

Выполняет лёгкую проверку доступности `IGraphRepository`.

Ответ `200`:

```json
{ "status": "ready", "repository": "ok" }
```

Ответ `503` (с заголовком `Retry-After`):

```json
{ "status": "unavailable", "repository": "unavailable" }
```

Схема `HealthStatusDto`: `status` — одно из `live`, `ready`, `unavailable`; `repository` (необязательное) — `ok` или `unavailable`.

### 2.6. `GET /openapi/v1.json` — спецификация OpenAPI

Возвращает спецификацию MetaQuery REST API в формате OpenAPI 3.1 (JSON). Спецификацию, которую генерирует работающий сервис, автоматически сверяют со снимком `docs/api/openapi.json` в тестах `MetaQuery.Api.Tests`; по ней можно генерировать клиенты.

## 3. Коды состояния HTTP и обработка ошибок на клиенте

| Код | Когда возвращается | Тело | Заголовки |
| :---: | :--- | :--- | :--- |
| `200` | запрос выполнен (в том числе 0 строк) | `QueryResponseDto`, `ok: true` | `X-Request-Id` |
| `400` | невалидный JSON или нарушена схема тела | `ProblemErrorDto`, `error: "invalid_request"` | `X-Request-Id` |
| `413` | тело больше `MaxRequestBodyBytes` (65 536 байт) | `ProblemErrorDto`, `error: "payload_too_large"` | `X-Request-Id` |
| `422` | ошибка лексики, синтаксиса, семантики или выполнения (`MQ100–MQ406`) | `QueryResponseDto`, `ok: false`, непустой `diagnostics` | `X-Request-Id` |
| `503` | хранилище недоступно или превысило таймаут (`MQ500–MQ503`) | `QueryResponseDto`, `ok: false` | `Retry-After`, `X-Request-Id` |
| `500` | необработанная внутренняя ошибка (`MQ900`) | `InternalErrorDto` — только `correlationId` | `X-Request-Id` |

`ProblemErrorDto` содержит три обязательных поля: `correlationId`, `error` (машинный код) и `message` (описание). Пример для `400`:

```json
{
  "correlationId": "req-01941234-abcd-7000-8000-000000000002",
  "error": "invalid_request",
  "message": "Request body must be valid JSON matching QueryRequestDto."
}
```

Пример для `413`:

```json
{
  "correlationId": "req-01941234-abcd-7000-8000-000000000003",
  "error": "payload_too_large",
  "message": "Request body exceeds MaxRequestBodyBytes limit (65536 bytes)."
}
```

Пример для `500`:

```json
{ "correlationId": "req-01941234-abcd-7000-8000-000000000006" }
```

**Рекомендации клиенту**

1. Сначала смотрите на HTTP-статус, затем разбирайте тело согласно таблице: схема тела зависит от статуса (`QueryResponseDto` для `200`/`422`/`503`, `ProblemErrorDto` для `400`/`413`, `InternalErrorDto` для `500`).
2. `400` и `413` — ошибки клиента. Повтор без изменения запроса бессмыслен: исправьте JSON или уменьшите тело.
3. `422` — ошибка в самом запросе или при его выполнении. Показывайте пользователю `diagnostics[].message` и подсвечивайте диапазон `start`–`end`, когда позиции не `null`. Повтор без изменения запроса не поможет.
4. `503` — временная ошибка хранилища. Повторяйте запрос не раньше, чем через `Retry-After` секунд, с ограничением числа попыток.
5. `500` — повторять автоматически не нужно; передайте `correlationId` разработчикам: текст запроса в логи не пишется, в них только SHA-256 хеш, длина запроса, `correlationId`, код результата и тайминги.
6. Не полагайтесь на точный текст `message`: для логики используйте `code`.
7. Для трассировки передавайте свой `X-Request-Id` (до 128 символов) и сверяйте его с `correlationId` в ответе.

## 4. Сериализация значений в JSON

Один и тот же набор типов используется для параметров запроса (`parameters`), параметров примеров и ячеек результата (`rows`).

| Тип значения MetaQuery | Представление в JSON | Пример |
| :--- | :--- | :--- |
| строка (`string`) | строка | `"Иванов"` |
| целое (`integer`, `int64`) | число без дробной части | `2` |
| десятичное (`decimal`) | число с дробной частью | `2.5` |
| логическое (`boolean`) | `true` / `false` | `true` |
| дата и время (`dateTime`) | строка в формате ISO 8601 | `"2025-09-01T09:00:00Z"` |
| `null` | `null` | `null` |
| объект (`{ ... }` в `return`) | вложенный JSON-объект (только в ячейках результата) | `{ "department": "ФИТ", "student": "Иванов" }` |

Правила:

- В `parameters` допустимы только скаляры (`ScalarValue`: строка, число, `boolean`, `null`); вложенные объекты и массивы не принимаются: при попытке передать, например, массив запрос завершается диагностикой `MQ400` (ответ `422`). Значение `dateTime` передаётся строкой ISO 8601; явный `null` считается переданным значением параметра.
- Ячейка результата (`QueryCellValue`) — скаляр или объект, значения внутри объекта устроены так же (рекурсивно).
- Схема не различает целое и десятичное: `5 div 2` даёт `decimal` (`2.5`), а целые значения приходят числами без дробной части.
- Массивов внутри ячеек нет: результат — таблица `columns` + `rows`. Для запроса с `return` скалярным или агрегатным выражением колонка называется `value`.
- Параметры привязываются только через `declare variable $x external;`. Объявленный параметр, которого нет в `parameters`, и переданный ключ без объявления — ошибка `MQ307` (ответ `422`).

Пример ячейки с вложенным объектом:

```json
{
  "ok": true,
  "correlationId": "req-01941234-abcd-7000-8000-000000000007",
  "columns": ["department", "student"],
  "rows": [
    ["ФИТ", { "id": "s-1", "name": "Иванов" }]
  ],
  "diagnostics": [],
  "timingsMs": { "totalMs": 2.0, "lexParseMs": 0.5, "semanticPlanMs": 0.3, "executionMs": 1.2 }
}
```

(Пример иллюстрирует форму вложенного объекта в ячейке; значения вымышленные.)

## 5. Примеры вызовов через `curl`

Во всех примерах сервис запущен на `http://localhost:8080` (`docker compose up --build --detach --wait`).

**Успешный запрос**

```bash
curl --fail-with-body \
  --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\")\nwhere $s.Course = 2\nreturn { id: $s.Id, name: $s.Name }", "parameters": {} }' \
  http://localhost:8080/api/v1/query
```

Ожидаемый результат: `200`, `ok: true`, колонки `id`, `name`, строки `s-1` и `s-4`.

**Запрос с внешним параметром**

```bash
curl --fail-with-body \
  --header "Content-Type: application/json" \
  --header "X-Request-Id: my-trace-001" \
  --data '{ "query": "declare variable $course external;\nfor $s in elements(\"Student\")\nwhere $s.Course = $course\nreturn { id: $s.Id, name: $s.Name }", "parameters": { "course": 2 } }' \
  http://localhost:8080/api/v1/query
```

Значение параметра передаётся только через `parameters`; подставлять данные пользователя в текст `query` нельзя. Ключ в `parameters` записывается без символа `$`: ключ `course` соответствует переменной `$course` (в диагностике `MQ307` имя также указывается без `$`, например `Missing external parameter 'course'.`).

**Запрос с ошибкой**

```bash
curl --include \
  --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\")\nwhere $c.Course = 2\nreturn { id: $s.Id }", "parameters": {} }' \
  http://localhost:8080/api/v1/query
```

Ожидаемый результат: статус `422`, `ok: false`, диагностика `MQ300` с позицией `start`/`end` (переменная `$c` не объявлена).

**Список примеров, пробы и спецификация**

```bash
curl http://localhost:8080/api/v1/examples
curl --fail http://localhost:8080/health/live
curl --fail http://localhost:8080/health/ready
curl http://localhost:8080/openapi/v1.json
```

## 6. Подключение MetaQuery из других модулей платформы

### 6.1. Через REST API (веб-портал, Python SDK, API Gateway)

1. Получите спецификацию: `GET /openapi/v1.json` (или файл `docs/api/openapi.json` из согласованного среза `docs/plan`) и сгенерируйте клиент для своего языка либо вызывайте `POST /api/v1/query` напрямую.
2. Формируйте тело `{ "query": "...", "parameters": { ... } }`. Динамические значения передавайте через `declare variable $x external;` и `parameters`, а не склейкой строк.
3. Проверяйте HTTP-статус и разбирайте тело по схеме статуса (раздел 3). Для `503` реализуйте повтор с учётом `Retry-After`.
4. Передавайте `X-Request-Id` и сохраняйте `correlationId` из ответа для связи с логами.
5. Для проверки доступности сервиса из оркестратора используйте `GET /health/live` (процесс) и `GET /health/ready` (процесс и хранилище).
6. Через API Gateway MetaQuery доступен как обычный Web API; сервис ходит к центральному хранилищу через Metagraph API / SDK, а клиенту хранилище не видно.

### 6.2. Через .NET-интерфейс `IMetaQueryEngine` (модули отчётов, LLM-агенты)

`IMetaQueryEngine` — публичный интерфейс из проекта `MetaQuery.Core` (файл `EngineContracts.fs`); его реализует `QueryService` в `MetaQuery.Application`. Интерфейс принимает `QueryRequestDto` и возвращает `QueryResponseDto` — те же плоские DTO, что и в REST-контракте, поэтому результат идентичен ответу `POST /api/v1/query` (HTTP-слой только отображает его в статус). REST-обработчик вызывает движок с токеном отмены `HttpContext.RequestAborted`. Точные сигнатуры методов смотрите в `EngineContracts.fs`.

Порядок подключения:

1. Добавьте ссылку на `MetaQuery.Core` (контракты) и `MetaQuery.Application` (реализация).
2. Зарегистрируйте в DI реализацию `IMetaQueryEngine` (`QueryService`) и репозиторий `IGraphRepository` (`InMemory` для демонстраций и тестов либо `Metagraph` для обращения к платформе). Подмена репозитория — паттерн Strategy, остальные слои менять не нужно.
3. Получите `IMetaQueryEngine` из контейнера и передавайте в него `QueryRequestDto` (`query` и `parameters`), по возможности вместе с токеном отмены.
4. Обрабатывайте ответ так же, как REST-клиент: `ok`, `diagnostics` (по `code`, а не по тексту сообщения), `columns` и `rows`. Для классификации ошибок используйте семейства кодов из раздела 7: `MQ1xx–MQ4xx` — ошибка запроса, `MQ5xx` — проблема хранилища (можно повторить), `MQ900` — внутренняя ошибка.
5. Таймаут (`MQ405`) и отмена вызывающей стороной (`MQ406`) различаются: при отмене токена вызывающего кода движок возвращает `MQ406`.

Особенности для LLM-агентов: давайте модели ограничения языка v0.1 (см. `docs/04_LANGUAGE_SPEC.md`, конструкции вне языка дают `MQ202`), а при `ok: false` возвращайте модели `diagnostics` с `code`, `message` и позициями — по ним запрос можно исправить и повторить. Ошибки `422` повторять без правки запроса бессмысленно.

## 7. Коды диагностики `MQ100–MQ900`

Полное описание кодов — в `docs/04_LANGUAGE_SPEC.md` (разделы 4.9 и 4.10).

| Класс | Коды | Смысл | HTTP-статус |
| :--- | :--- | :--- | :---: |
| Лексика | `MQ100` незакрытая строка; `MQ101` недопустимый символ; `MQ102` незакрытый комментарий; `MQ103` неверный числовой литерал или переполнение `int64` | запрос не разобран на токены | `422` |
| Синтаксис | `MQ200` неожиданный токен или структура; `MQ201` неожиданный конец запроса; `MQ202` конструкция не поддерживается в v0.1; `MQ203` превышен размер или глубина AST | запрос не разобран по грамматике | `422` |
| Семантика | `MQ300` переменная не объявлена; `MQ301` повторное объявление; `MQ302` неизвестная функция; `MQ303` неверное число аргументов; `MQ304` неверный аргумент шага навигации; `MQ305` несовместимые типы литералов; `MQ306` смешение агрегатов и полей кортежа; `MQ307` несоответствие внешних переменных и `parameters`; `MQ308` недопустимый `limit`/`offset`; `MQ309` дубликат ключа в объекте, `return $element` или `order by` в агрегате | статическая проверка не пройдена | `422` |
| Выполнение | `MQ400` тип в сравнении, логике, свойстве или дате; `MQ401` тип или деление на 0 в арифметике; `MQ402` неверный тип в агрегате; `MQ403` превышен `MaxRows` или `MaxSourceRows`; `MQ404` превышен `MaxDescendantDepth`; `MQ405` таймаут; `MQ406` отмена | ошибка во время исполнения | `422` |
| Хранилище | `MQ500` недоступно; `MQ501` таймаут; `MQ502` некорректный ответ; `MQ503` ошибка провайдера | проблема со стороны `IGraphRepository` | `503` + `Retry-After` |
| Внутренняя | `MQ900` необработанная ошибка | в ответе только `correlationId` | `500` |

Превышение лимита всегда возвращает ошибку, а не тихо обрезает результат.

## 8. Лимиты (`MetaQuery:Limits`)

| Параметр | По умолчанию | Что ограничивает | Код ошибки |
| :--- | :---: | :--- | :--- |
| `MaxQueryChars` | 20 000 | длина текста запроса | — (контракт: `maxLength` поля `query`) |
| `MaxAstDepth` | 64 | глубина AST | `MQ203` |
| `MaxSourceRows` | 10 000 | число строк источника | `MQ403` |
| `MaxDescendantDepth` | 32 | глубина обхода `descendants` | `MQ404` |
| `NavigationBatchSize` | 200 | размер пачки при навигации (1 вызов хранилища на пачку) | — |
| `MaxRows` | 1 000 | число строк результата | `MQ403` |
| `ExecutionTimeoutSeconds` | 10 | время выполнения запроса | `MQ405` |
| `MaxRequestBodyBytes` | 65 536 | размер тела HTTP-запроса | HTTP `413` |
| `MaxParameters` | 32 | число записей в `parameters` | — (контракт: `maxProperties` поля `parameters`) |

Значения по умолчанию заданы в разделе 2.5 `docs/02_ARCHITECTURE.md`; параметры настраиваются в секции конфигурации `MetaQuery:Limits`.
