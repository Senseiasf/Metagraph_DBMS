# MetaQuery

**MetaQuery** — XQuery-подобный язык запросов к метаграфу и модуль его выполнения. Модуль принимает запрос по REST, читает граф из хранилища и возвращает таблицу либо структурированную диагностику. Он входит в многомерно-метаграфовую платформу как функциональный модуль: клиент работает только с MetaQuery, а хранилище остаётся за ним.

Написан на F# под .NET 10.

## Возможности

- **Язык v0.1.** Выражения `for`, `let`, `where`, `order by`, `return`, навигация по связям и вложенности, агрегаты, типизированные внешние параметры.
- **Два хранилища за одним интерфейсом.** Демонстрационный набор из JSON-файла (`InMemory`) и хранилище Metagraph по HTTP (`Metagraph`); движок не зависит от того, какое выбрано.
- **Контракт REST API соблюдается и проверяется.** Сервис публикует спецификацию OpenAPI 3.1, и тест сверяет её с закреплённым снимком.
- **Диагностика как данные.** Ошибка запроса возвращается кодом, позицией и текстом; при внутреннем сбое наружу уходит только идентификатор запроса.
- **Наблюдаемость.** Журнал, метрики и трейсы по каждому запросу — без текста самого запроса.

## Устройство

```text
Lexer → Parser → AST → SemanticValidator → ValidatedQuery → Planner → LogicalPlan → PlanExecutor ⇄ IGraphRepository → QueryResult
```

| Проект | Назначение |
| :--- | :--- |
| `src/MetaQuery.Core` | Контракты: значения, домен, AST, логический план, диагностика, лимиты |
| `src/MetaQuery.Syntax` | Лексер и парсер (FParsec) |
| `src/MetaQuery.Semantics` | Семантическая проверка и планировщик |
| `src/MetaQuery.Execution` | Исполнитель плана и вычисление выражений |
| `src/MetaQuery.Storage.InMemory` | Хранилище из JSON-файла |
| `src/MetaQuery.Storage.Metagraph` | HTTP-клиент и адаптер хранилища Metagraph |
| `src/MetaQuery.Application` | `QueryService`: конвейер от запроса к ответу |
| `src/MetaQuery.Api` | REST API |
| `src/MetaQuery.Cli` | Утилита `mq run` |
| `src/MetaQuery.Web` | Веб-песочница на React, TypeScript и Monaco Editor |

Границы между проектами проверяет `MetaQuery.ArchitectureTests`: ядро не зависит ни от одного проекта, а синтаксис, семантика, исполнитель и хранилища ссылаются только на ядро. Ещё одно хранилище подключается через порт `IGraphRepository` без изменений в остальных слоях.

## Требования

- .NET SDK 10.0.115 или более новый в рамках 10.0 (`global.json`).
- Docker и Docker Compose — для запуска в контейнере.
- Node.js 22 с npm — для веб-песочницы.

## Быстрый старт

```bash
dotnet restore MetaQuery.sln
dotnet build MetaQuery.sln --configuration Release
dotnet test MetaQuery.sln --configuration Release --no-build

dotnet run --project src/MetaQuery.Api --configuration Release -- --urls http://localhost:8080
```

```bash
curl --request POST http://localhost:8080/api/v1/query \
  --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\") return { name: $s.Name }", "parameters": {} }'
```

Тот же контур в контейнере, вместе с собранной песочницей:

```bash
docker compose up --build --detach --wait
curl --fail http://localhost:8080/health/ready
```

Песочница открывается на `http://localhost:8080/`. Первая сборка скачивает образы SDK и ставит зависимости песочницы, поэтому нужна сеть. Остановить контур: `docker compose down`.

## REST API

| Метод | Путь | Назначение |
| :--- | :--- | :--- |
| `POST` | `/api/v1/query` | Выполнить запрос |
| `GET` | `/api/v1/examples` | Примеры запросов для песочницы |
| `GET` | `/health/live` | Процесс запущен |
| `GET` | `/health/ready` | Процесс и хранилище готовы |
| `GET` | `/openapi/v1.json` | Спецификация OpenAPI 3.1 |

### Выполнить запрос

В теле — текст запроса и значения внешних параметров:

```bash
curl --request POST http://localhost:8080/api/v1/query \
  --header "Content-Type: application/json" \
  --header "X-Request-Id: demo-001" \
  --data '{ "query": "for $s in elements(\"Student\") where $s.Course = 2 return { id: $s.Id, name: $s.Name }", "parameters": {} }'
```

```json
{
  "ok": true,
  "correlationId": "demo-001",
  "columns": ["id", "name"],
  "rows": [["s-1", "Иванов"], ["s-4", "Кузнецова"]],
  "diagnostics": [],
  "timingsMs": { "totalMs": 0.65, "lexParseMs": 0.21, "semanticPlanMs": 0.09, "executionMs": 0.18 }
}
```

| Поле | Тип | Описание |
| :--- | :--- | :--- |
| `query` | строка | Обязательное. Не длиннее `MaxQueryChars` |
| `parameters` | объект | Необязательное. Значения внешних переменных, только скаляры; не более `MaxParameters` |

Неизвестное поле в теле отклоняется с `400`.

При ошибке запроса `ok` равно `false`, а в `diagnostics` перечислены коды с позициями. Строки и колонки считаются с 1, колонка — в кодовых единицах UTF-16:

```json
{
  "ok": false,
  "correlationId": "demo-422",
  "columns": [],
  "rows": [],
  "diagnostics": [
    {
      "code": "MQ300",
      "severity": "error",
      "message": "Unknown variable '$c'.",
      "start": { "line": 2, "column": 7 },
      "end": { "line": 2, "column": 9 }
    }
  ],
  "timingsMs": { "totalMs": 1.4, "lexParseMs": 0.3, "semanticPlanMs": 0.9, "executionMs": 0 }
}
```

### Статусы ответа

| Статус | Когда | Тело |
| :--- | :--- | :--- |
| `200` | Запрос выполнен, в том числе при нуле строк | `QueryResponseDto` |
| `400` | Тело не JSON или не соответствует схеме | `correlationId`, `error`, `message` |
| `413` | Тело больше `MaxRequestBodyBytes` | `correlationId`, `error`, `message` |
| `422` | Ошибка лексики, синтаксиса, семантики или выполнения (`MQ1xx`–`MQ4xx`) | `QueryResponseDto` |
| `503` | Хранилище недоступно (`MQ500`–`MQ503`); обязателен заголовок `Retry-After` | `QueryResponseDto` |
| `500` | Внутренняя ошибка (`MQ900`) | Только `correlationId` |

### Идентификатор запроса

Клиент может передать заголовок `X-Request-Id` строкой до 128 символов. Это же значение возвращается в заголовке ответа и в поле `correlationId` и попадает в журнал, метрики и трейс. Без заголовка (или если он непригоден) сервис выдаёт свой идентификатор.

Проверка готовности при недоступном хранилище возвращает `503` с `Retry-After` и телом `{"status":"unavailable","repository":"unavailable"}`.

### Примеры и спецификация

`GET /api/v1/examples` возвращает массив из 43 запросов из каталога `examples/queries` с полями `id`, `title`, `query` и `parameters`. Закреплённый снимок спецификации лежит в `tests/MetaQuery.Api.Tests/openapi.snapshot.json`.

## Конфигурация

Настройки читаются из стандартных источников ASP.NET Core. В переменных окружения двоеточие заменяется на двойное подчёркивание: `MetaQuery__Storage__Provider`.

### Хранилище

| Настройка | По умолчанию | Описание |
| :--- | :--- | :--- |
| `MetaQuery:Storage:Provider` | `InMemory` | `InMemory` или `Metagraph` |
| `MetaQuery:Storage:FixturePath` | `examples/graph.fixture.json` | Файл графа для `InMemory` |
| `MetaQuery:Storage:BaseUrl` | — | Адрес хранилища; обязателен для `Metagraph` |
| `MetaQuery:Storage:RequestTimeoutSeconds` | `3` | Таймаут одного запроса к хранилищу |
| `MetaQuery:Storage:Revision` | Текущая ревизия | Чтение одной фиксированной ревизии |

```bash
MetaQuery__Storage__Provider=Metagraph \
MetaQuery__Storage__BaseUrl=http://localhost:5080 \
  dotnet run --project src/MetaQuery.Api --configuration Release -- --urls http://localhost:8080
```

Для `Metagraph` модуль читает граф по HTTP и повторяет запрос до двух раз при временных сбоях. Обмен с хранилищем проверяется контрактными тестами на HTTP-стабе. Неверная настройка хранилища останавливает сервис при старте.

### Лимиты

Задаются в секции `MetaQuery:Limits`. Превышение любого лимита возвращает ошибку, а не усечённый результат.

| Настройка | По умолчанию | Что ограничивает | Код |
| :--- | :--- | :--- | :--- |
| `MaxQueryChars` | 20 000 | Длина текста запроса | `MQ203` |
| `MaxAstDepth` | 64 | Глубина дерева выражения | `MQ203` |
| `MaxSourceRows` | 10 000 | Число строк источника | `MQ403` |
| `MaxDescendantDepth` | 32 | Глубина обхода `descendants` | `MQ404` |
| `MaxRows` | 1 000 | Число строк результата | `MQ403` |
| `ExecutionTimeoutSeconds` | 10 | Время выполнения запроса | `MQ405` |
| `MaxRequestBodyBytes` | 65 536 | Размер тела HTTP-запроса | HTTP `413` |
| `MaxParameters` | 32 | Число внешних параметров | `MQ203` |
| `NavigationBatchSize` | 200 | Размер пачки при навигации | — |

### Телеметрия

Без настроек журнал пишется в консоль, метрики и трейсы доступны SDK. Экспорт в коллектор по OTLP включается адресом:

| Настройка | Описание |
| :--- | :--- |
| `MetaQuery:Telemetry:OtlpEndpoint` | Адрес коллектора OTLP |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | То же, стандартной переменной |

## Язык MetaQuery v0.1

```text
declare variable $course external;        (: пролог: внешние параметры :)
for $s in elements("Student")             (: хотя бы один for; первый — из elements :)
for $d in neighbors($s, "R", out)         (: далее for или let в любом порядке; необязательно :)
let $x := $s.Course * 10
where $s.Course = $course                 (: условие должно быть boolean; необязательно :)
order by $s.Name ascending                (: необязательно :)
return { name: $s.Name, course: $x }
limit 10                                   (: необязательно; после return :)
offset 0
```

Комментарии записываются как `(: текст :)`. Ключевые слова строчные, регистр имеет значение. После запроса не должно быть лишнего текста.

### Источники в `for`

| Источник | Что возвращает |
| :--- | :--- |
| `elements("T")` | Все элементы типа `T` |
| `neighbors($x, "R", out)` | Соседей по связи типа `R` в направлении `out`, `in` или `any` |
| `neighbors($x, out)` | Соседей по связям любого типа |
| `children($x)` или `children($x, "T")` | Непосредственных детей элемента |
| `descendants($x)` или `descendants($x, "T")` | Всех потомков до заданной глубины, без повторов |

### Значения и операторы

Типы: `string`, `integer`, `decimal`, `boolean`, `dateTime`, `null`. Свойства читаются через точку (`$s.Name`); у любого элемента есть `Id` и `Type`. Отсутствующее свойство даёт `null`.

- Арифметика: `+ - * div mod`, только для чисел; `5 div 2` равно `2.5`.
- Сравнения: `= != < <= > >=`; `null = null` истинно, сравнение `null` по величине ложно.
- Логика: `and`, `or`, `not`.
- Функции: `contains(str, sub)`, `dateTime(str)`, `count(expr)`, `sum(expr)`, `min(expr)`, `max(expr)`.
- Агрегаты в `return` дают одну строку; смешивать их с обычными полями и использовать `order by` в агрегатном запросе нельзя.
- `return { ключ: выражение, … }` задаёт колонки; вложенный объект допустим как значение.
- `limit N` и `offset N` применяются после сортировки.

### Примеры

Все примеры выполняются на наборе `examples/graph.fixture.json`.

Фильтр и проекция — две строки: `s-1 Иванов`, `s-4 Кузнецова`:

```text
for $s in elements("Student")
where $s.Course = 2
return { id: $s.Id, name: $s.Name }
```

Внешний параметр передаётся отдельно от текста — в поле `parameters`: `{ "course": 2 }`:

```text
declare variable $course external;

for $s in elements("Student")
where $s.Course = $course
order by $s.Name ascending
return { id: $s.Id, name: $s.Name }
```

Переход по связи — три строки, например `Иванов` и `Алгоритмы`:

```text
for $s in elements("Student")
for $d in neighbors($s, "ENROLLED_IN", out)
where $d.Code = "CS101"
return { student: $s.Name, discipline: $d.Name }
```

`let`, арифметика и сортировка по убыванию — `Сервер ИУ9` (2000000), затем `Сервер ИУ5` (1000000):

```text
for $c in elements("Computer")
let $mb := $c.Hdd * 1000
where $c.Server = true and $mb >= 500000
order by $mb descending
return { name: $c.Name, storageMb: $mb }
```

Агрегаты — одна строка `5`, `4.8`, `4.46`:

```text
for $dep in elements("Department")
for $s in descendants($dep, "Student")
where $s.Rating != null
return { total: count($s), best: max($s.Rating), averageRating: sum($s.Rating) div count($s.Rating) }
```

`null` в данных — `s-5 Смирнов` с пустым рейтингом:

```text
for $s in elements("Student")
where $s.Rating = null
return { id: $s.Id, name: $s.Name, rating: $s.Rating }
```

Скалярный `return` с одной колонкой `value`, `limit` и `offset` — `Петров`, `Иванов`:

```text
for $s in elements("Student")
order by $s.Course ascending, $s.Name ascending
return $s.Name
limit 2 offset 1
```

Каталог готовых запросов — 43 запроса с параметрами — возвращает `GET /api/v1/examples`.

Пользовательские данные передавайте только через `parameters`. Склеивать их в текст запроса нельзя.

## Диагностика

| Код | Причина |
| :--- | :--- |
| `MQ100`–`MQ103` | Лексика: незакрытая строка, недопустимый символ, незакрытый комментарий, неверное число |
| `MQ200`–`MQ203` | Синтаксис: неожиданный токен, неожиданный конец, неподдерживаемая конструкция, слишком глубокое выражение |
| `MQ300`–`MQ309` | Семантика: переменная не объявлена или объявлена дважды, неизвестная функция, неверное число аргументов, несовместимые типы, параметры не соответствуют объявлению, неверный `limit`, агрегат смешан с полями |
| `MQ400`–`MQ406` | Выполнение: неверный тип, деление на ноль, лимит строк, глубина `descendants`, таймаут, отмена |
| `MQ500`–`MQ503` | Хранилище: недоступно, таймаут, некорректный ответ, отказ |
| `MQ900` | Внутренняя ошибка |

## Клиент командной строки

```bash
dotnet run --project src/MetaQuery.Cli --configuration Release -- run \
  --file examples/queries/students-course.mq \
  --fixture examples/graph.fixture.json
```

Запрос можно задать флагом `--query`, параметр — флагом `--param имя=значение`. Клиент читает граф только из файла и всегда работает с `InMemory`. В стандартный вывод пишется тот же JSON, что возвращает REST API; код возврата `0` при успехе и `1` при ошибке запроса.

## Веб-песочница

Редактор Monaco со списком примеров, таблица результата, панель диагностики и экспорт результата. В режиме разработки сервер пересылает `/api` на `http://localhost:8080`:

```bash
cd src/MetaQuery.Web
npm ci
npm run dev
```

`npm run build` собирает песочницу в `dist/`. Образ Docker кладёт сборку в `wwwroot/`, и API раздаёт её по адресу `/`.

## Наблюдаемость

На каждый запрос пишется одна строка журнала:

```text
MetaQuery request completed. CorrelationId=… QuerySha256=… QueryLength=… Outcome=… DiagnosticCode=… ExceptionType=… TotalMs=… LexParseMs=… SemanticPlanMs=… ExecutionMs=…
```

Запрос представлен хешем SHA-256 и длиной; его текст в журнал, метрики и трейсы не попадает. `Outcome` принимает значения `ok`, `query_error`, `storage_error` и `internal_error`.

| Сигнал | Имя | Атрибуты |
| :--- | :--- | :--- |
| Счётчик запросов | `metaquery.requests` | `metaquery.outcome`, `metaquery.code` |
| Гистограмма времени, мс | `metaquery.request.duration` | `metaquery.stage`: `total`, `lex_parse`, `semantic_plan`, `execution` |
| Span выполнения | `MetaQuery.executeQuery` | `metaquery.correlation_id`, `metaquery.query_sha256`, `metaquery.outcome`, `metaquery.code`, `metaquery.rows` |

Метрики и трейсы публикуются под именем `MetaQuery`; сервис в ресурсе телеметрии называется так же.

## Тесты

```bash
dotnet test MetaQuery.sln --configuration Release --no-build

dotnet tool restore
dotnet fantomas check src tests
dotnet format MetaQuery.sln --verify-no-changes
```

| Проект | Что проверяет | Тестов |
| :--- | :--- | ---: |
| `MetaQuery.Core.Tests` | Значения, правила `null`, коды, лимиты | 18 |
| `MetaQuery.Syntax.Tests` | Лексер, парсер, приоритеты, позиции ошибок | 101 |
| `MetaQuery.Semantics.Tests` | `MQ300`–`MQ309` и планировщик | 30 |
| `MetaQuery.Execution.Tests` | Навигация, агрегаты, лимиты `MQ403`–`MQ406` | 34 |
| `MetaQuery.Storage.Tests` | Контракт `IGraphRepository` на `InMemory` и `Metagraph` через HTTP-стаб | 27 |
| `MetaQuery.Golden.Tests` | Запросы из `examples/queries` против эталонов `examples/expected` | 44 |
| `MetaQuery.Api.Tests` | HTTP-статусы, `X-Request-Id`, контракт OpenAPI, хранилища, телеметрия | 26 |
| `MetaQuery.Cli.Tests` | Запуск `mq run` как внешнего процесса | 15 |
| `MetaQuery.ArchitectureTests` | Граф зависимостей проектов | 3 |

Сборка и тесты проходят с нулём предупреждений: предупреждения считаются ошибками.

## Структура репозитория

```text
.
├── MetaQuery.sln
├── global.json                         требуемая версия .NET SDK
├── Directory.Build.props               общие свойства проектов
├── Directory.Packages.props            центральные версии пакетов
├── Dockerfile, docker-compose.yml      контур API с песочницей
├── .github/workflows/ci.yml            сборка, тесты и формат в CI
├── examples/                           демонстрационный граф, запросы, эталоны
├── src/                                код модуля
└── tests/                              тесты
```

## Что не входит в v0.1

Изменение графа, транзакции, `group by`, вложенные FLWOR, пользовательские функции и произвольный XQuery, Cypher или SPARQL отклоняются с кодом `MQ202`.
