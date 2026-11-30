# 2. Архитектура MetaQuery

Документ описывает архитектуру модуля. Решения записаны в виде ADR в `docs/adr/` (задачи 1.1 и 1.2). Изменить решение можно только новым ADR.

У каждого решения есть статус. «Зафиксировано» значит, что решение принято командой и ни от кого не зависит. «Предположение» значит, что решение опирается на контракт другой команды; его проверяют в задаче 1.3, а пока ответа нет, действует запасной вариант, записанный в ADR.

## 2.1. Место модуля в платформе

По `mg_architect_v1.pdf` (схема на стр. 2, общие замечания на стр. 3):

- MetaQuery — функциональный модуль платформы. Его вызывают через API Gateway / Web API. Язык, похожий на XQuery, нужен модулю отчётов, LLM-агентам и Python SDK, поэтому контракт MetaQuery должен быть публичным и стабильным.
- К хранилищу модуль обращается через Metagraph API / SDK ядра платформы. Этот контракт определяет команда ядра; мы его получаем, а не придумываем.
- Платформа — один репозиторий с отдельными каталогами модулей. Всё запускается через общий Docker Compose.
- Каждая команда готовит: запускаемый модуль; OpenAPI-контракт или публичный .NET-интерфейс; демонстрационный сценарий; Dockerfile; `/health`; журналирование основных операций; модульные тесты; несколько интеграционных тестов с тестовым хранилищем; краткое руководство разработчика; демонстрационные данные.

Поэтому у MetaQuery два способа доступа (ADR-0004):

1. REST + OpenAPI — основной путь для портала, шлюза и модулей на других языках.
2. Публичный .NET-интерфейс `IMetaQueryEngine` — для модулей платформы на .NET, которые подключают MetaQuery как библиотеку.

## 2.2. Архитектурное решение

Внутри MetaQuery — чистое ядро, вокруг него — адаптеры. Ядро не знает о HTTP, JSON, тексте запроса и конкретном хранилище. Хранилище выбирается в одном месте — в composition root.

```text
Песочница (браузер) ─┐
CLI (mq run …)       ─┼─→ Api: эндпоинты, DTO, лимиты ─┐
Другие модули (.NET) ─┘         │                      │
                                 │  IMetaQueryEngine    │
                                 ↓                      ↓
                         Application: QueryService (конвейер, параметры, лимиты)
                                 │
   Lexer → Parser → AST → семантическая проверка → ValidatedQuery → Planner → LogicalPlan
                                 │
                            Executor ⇄ IGraphRepository (порт)
                                 │                 │
                                 ↓                 ↓
                         QueryResult      InMemory   Metagraph (API/SDK ядра)
                                 │
                        Response DTO → JSON
```

Правила:

- У каждого перехода есть явный тип. Слой не передаёт вниз словарь с неоговорёнными полями и строку, которую другой слой разбирает заново.
- Параметры запроса идут типизированными значениями: JSON → PropertyValue → привязка внешней переменной → окружение исполнителя. Подстановка текста запрещена (ADR-0004).
- Внешние переменные объявляются в тексте запроса (`declare variable $x external;`) и получают значения только через `parameters`.
- Ошибки в запросе — это данные: код, серьёзность, сообщение, диапазон в исходном тексте.

## 2.3. Проекты и зависимости

| Проект | Содержит | Зависит от |
|---|---|---|
| `MetaQuery.Core` | доменные типы, значения и операции сравнения, диагностика, результат, лимиты | — |
| `MetaQuery.Syntax` | токены, лексер, типы AST, парсер | Core |
| `MetaQuery.Semantics` | таблица символов, проверка типов, `ValidatedQuery` | Core, Syntax |
| `MetaQuery.Planner` | логический план, планировщик | Core, Syntax, Semantics |
| `MetaQuery.Storage.Abstractions` | `IGraphRepository`, `StorageError` | Core |
| `MetaQuery.Execution` | вычисление выражений, исполнитель плана | Core, Storage.Abstractions, Planner |
| `MetaQuery.Storage.InMemory` | реализация порта на снимке данных в памяти, загрузка fixture | Core, Storage.Abstractions |
| `MetaQuery.Storage.Metagraph` | адаптер порта к Metagraph API / SDK | Core, Storage.Abstractions |
| `MetaQuery.Application` | `QueryService`, `IMetaQueryEngine`, запрос и ответ на уровне приложения | Core и все проекты конвейера, Storage.Abstractions |
| `MetaQuery.Cli` | командная строка `mq` | Application, Storage.InMemory, Storage.Metagraph |
| `MetaQuery.Api` | Minimal API, DTO, OpenAPI, конфигурация, health, composition root | Application, Storage.InMemory, Storage.Metagraph |
| `MetaQuery.Web` | песочница на Fable + Feliz | только JSON-контракт Api |

Ограничения:

- Core не знает о FParsec, ASP.NET Core, JSON, HTTP и файловой системе.
- Syntax не обращается к хранилищу и не вычисляет выражения.
- Planner не разбирает исходный текст; в плане только операции языка.
- Execution не знает о тексте запроса и обращается к хранилищу только через порт.
- Web не разбирает MetaQuery; ошибки подсвечиваются по диапазону, который вернул сервер.
- Циклических ссылок между проектами нет. Схему зависимостей проверяет тест в `MetaQuery.ArchitectureTests` (задача 1.4).

## 2.4. Доменная модель

Доменная модель — предположение (ADR-0002), пока команда ядра не подтвердит модель Metagraph API. `Element` и `Relation` описывают то, что нужно MetaQuery, а не копию модели ядра; соответствие настраивает адаптер.

```fsharp
type ElementId = ElementId of string
type RelationId = RelationId of string
type ElementType = ElementType of string
type RelationType = RelationType of string
type PropertyName = PropertyName of string

type Direction =
    | Outgoing
    | Incoming
    | AnyDirection

type PropertyValue =
    | StringValue of string
    | IntegerValue of int64
    | DecimalValue of decimal
    | BooleanValue of bool
    | DateTimeValue of DateTimeOffset
    | NullValue

type Element = {
    Id: ElementId
    Type: ElementType
    Properties: Map<PropertyName, PropertyValue>
    ParentId: ElementId option
}

type Relation = {
    Id: RelationId
    Type: RelationType
    From: ElementId
    To: ElementId
    Properties: Map<PropertyName, PropertyValue>
}

type GraphSnapshot = {
    Elements: Map<ElementId, Element>
    Relations: Relation list
}
```

Правила модели:

- В элементе отсутствие свойства и `NullValue` — разные вещи. В языке оба случая дают `NullValue` (раздел 6.7 спецификации).
- Вложенность задаётся через `ParentId`: у элемента не больше одного родителя. Если в модели ядра элемент может входить в несколько контейнеров, порт придётся менять; это вопрос из задачи 1.3.
- Сравнение, равенство и арифметика значений написаны один раз, в модуле `ValueOps` (`MetaQuery.Core/ValueOps.fs`). Правила — в разделе 6.7 спецификации.

Результат запроса — таблица:

```fsharp
type QueryValue =
    | Scalar of PropertyValue
    | Object of QueryValueField list
and QueryValueField = PropertyName * QueryValue

type ColumnName = ColumnName of string
type Row = QueryValue list                          // по порядку Columns
type QueryResult = {
    Columns: ColumnName list
    Rows: Row list
}
```

Диагностика:

```fsharp
type SourcePosition = { Line: int; Column: int }     // с единицы
type SourceSpan = { Start: SourcePosition; End: SourcePosition; Length: int }
type DiagnosticSeverity = Error | Warning
type DiagnosticCode = DiagnosticCode of string      // "MQ300", таблица в 6.11
type Diagnostic = {
    Code: DiagnosticCode
    Severity: DiagnosticSeverity
    Message: string                                  // для пользователя, на русском
    Span: SourceSpan option
}
```

Строка и колонка считаются с единицы. Колонка считается в символах UTF-16, как в FParsec и Monaco. `End` — позиция сразу после последнего символа диапазона. Песочница при подсветке вычитает единицу.

## 2.5. Порт хранилища

Порт принадлежит MetaQuery. Его форма определяется тем, что нужно исполнителю: пакетные вызовы и явные лимиты. Адаптеры переводят операции порта на язык Metagraph API.

```fsharp
type PageLimit = PageLimit of int                    // больше нуля

/// Ошибка хранилища. Никогда не превращается в пустой результат.
type StorageError =
    | ProviderUnavailable of endpoint: string * inner: exn
    | ProviderTimeout of endpoint: string
    | ProviderRejected of statusCode: int * details: string
    | InvalidProviderResponse of endpoint: string * details: string
    | LimitExceeded of name: string * value: int

type StorageResult<'T> = Task<Result<IReadOnlyList<'T>, StorageError>>

type IGraphRepository =
    /// Элементы типа; не больше limit, в порядке, который репозиторий считает базовым.
    abstract GetElementsByType :
        elementType: ElementType * limit: PageLimit * cancellationToken: CancellationToken ->
            StorageResult<Element>
    /// Элементы по идентификаторам. Отсутствующие ID не возвращаются и не считаются ошибкой.
    abstract GetElementsByIds :
        elementIds: IReadOnlyList<ElementId> * cancellationToken: CancellationToken ->
            StorageResult<Element>
    /// Связи, у которых конец, выбранный direction, принадлежит одному из elementIds.
    abstract GetRelations :
        elementIds: IReadOnlyList<ElementId> * relationType: RelationType option *
        direction: Direction * limit: PageLimit * cancellationToken: CancellationToken ->
            StorageResult<Relation>
    /// Непосредственно вложенные элементы для каждого из parentIds.
    abstract GetChildren :
        parentIds: IReadOnlyList<ElementId> * childType: ElementType option *
        limit: PageLimit * cancellationToken: CancellationToken ->
            StorageResult<Element>
    /// Все вложенные элементы до глубины maxDepth. Каждый ID встречается один раз, сам rootId не входит.
    abstract GetDescendants :
        rootId: ElementId * descendantType: ElementType option * maxDepth: int *
        limit: PageLimit * cancellationToken: CancellationToken ->
            StorageResult<Element>
```

Почему контракт такой:

- Пакетные вызовы. `for $y in neighbors($x, …)` выполняется для каждого кортежа. Исполнитель собирает идентификаторы кортежей пакетами по `NavigationBatchSize` (раздел 2.11) и делает один вызов порта на пакет. Если порт принимает один ID на вызов, переход по связи для 200 элементов превращается в 200 сетевых запросов.
- Ошибки в типе. `Result<_, StorageError>` заставляет обработать ошибку на этапе компиляции. Адаптер ловит свои исключения на границе и переводит их в `StorageError`; наружу порт исключений не бросает.
- Лимиты в контракте. Каждая операция, которая может вернуть много данных, принимает `PageLimit`. Запросить «всё» через порт нельзя.
- Связи возвращаются целиком. `GetRelations` возвращает `Relation`, а не только элемент. Свойства связи в язык v0.1 не входят, но порт их не теряет.

Что порту нужно от Metagraph API. Это вопросы из задачи 1.3.

| Операция порта | Нужно от API ядра | Если API этого не умеет |
|---|---|---|
| `GetElementsByType` | выборка элементов типа с ограничением числа | адаптер читает все и обрезает; ограничение фиксируется в ADR-0002 |
| `GetElementsByIds` | элементы по списку ID | адаптер читает по одному с ограниченным числом параллельных запросов |
| `GetRelations` | связи по концу с типом и направлением | адаптер запрашивает связи элемента и фильтрует сам |
| `GetChildren` | как в API представлена вложенность | вопрос команде ядра; пока считаем, что через `ParentId` |
| `GetDescendants` | обход на сервере или только непосредственные дети | обход в адаптере через `GetChildren` с защитой от циклов и `maxDepth` |

Реализации:

- `InMemoryGraphRepository` — неизменяемый `GraphSnapshot`, загруженный из JSON fixture. Все операции детерминированы, результат идёт в порядке fixture. При обходе потомков ведётся множество посещённых ID, поэтому цикл во вложенности не приводит к зацикливанию.
- `MetagraphRepository` — адаптер к Metagraph API / SDK. Типы данных провайдера берутся из SDK ядра или генерируются из его OpenAPI, вручную их писать нельзя. URL, таймаут и лимиты приходят из конфигурации. Сбои сети, таймаут и некорректный ответ переводятся в `StorageError`. Повторные попытки — только через общую политику (`Microsoft.Extensions.Http.Resilience`); все операции порта — чтения, поэтому их можно повторять.

Тестовый дубль — `MetagraphStub`: HTTP-стаб, который отвечает по OpenAPI-контракту ядра на тех же fixture. Он используется только в тестах. Один набор контрактных тестов прогоняется на `InMemoryGraphRepository` и на `MetagraphRepository` над стабом. Когда у команды ядра появится тестовое хранилище, тот же набор прогоняется на нём. Так выполняется требование «несколько интеграционных тестов с тестовым хранилищем».

## 2.6. AST

AST описывает синтаксис. Типы AST целиком появляются уже на этапе 1, чтобы дальше менялся только парсер.

```fsharp
type VariableName = VariableName of string
type FunctionName = FunctionName of string

type BinaryOperator =
    | Equal | NotEqual | Less | LessOrEqual | Greater | GreaterOrEqual
    | Add | Subtract | Multiply | Divide | Modulo
    | And | Or

type UnaryOperator = Not | Negate

type Expression =
    | Literal of PropertyValue * SourceSpan
    | Variable of VariableName * SourceSpan
    | Property of Expression * PropertyName * SourceSpan
    | FunctionCall of FunctionName * Expression list * SourceSpan
    | Binary of BinaryOperator * Expression * Expression * SourceSpan
    | Unary of UnaryOperator * Expression * SourceSpan
    | ObjectLiteral of (PropertyName * Expression) list * SourceSpan

type Axis =
    | Children          // непосредственные вложенные элементы
    | Descendants       // все вложенные элементы
    | Outgoing          // связь исходит из элемента
    | Incoming          // связь входит в элемент
    | AnyDirection

/// Один шаг навигации. Не зависит от того, как он записан в тексте запроса.
type Source =
    | RootElements of ElementType * SourceSpan
    | Step of origin: Expression * axis: Axis * name: string option * SourceSpan

type ForBinding = { Variable: VariableName; Source: Source; Span: SourceSpan }
type LetBinding = { Variable: VariableName; Expression: Expression; Span: SourceSpan }

type Clause =
    | ForClause of ForBinding
    | LetClause of LetBinding

type OrderItem = { Expression: Expression; Descending: bool; Span: SourceSpan }

type Projection =
    | ObjectProjection of (PropertyName * Expression) list
    | ValueProjection of Expression

type ExternalDeclaration = { Variable: VariableName; Span: SourceSpan }

type QueryAst = {
    Prolog: ExternalDeclaration list
    Clauses: Clause list                  // первый элемент — всегда ForClause
    Where: Expression option
    OrderBy: OrderItem list
    Return: Projection * SourceSpan
    Limit: (int * SourceSpan) option
    Offset: (int * SourceSpan) option
    Span: SourceSpan
}
```

- Шаг навигации записан как «откуда, по какой оси, с каким именем». Вызов `neighbors($s, "REL", out)` и путь `$s/REL` — два способа записи одного шага. Если выданный команде синтаксис окажется XPath-подобным, поменяются `Parser.fs` и таблица токенов, а Semantics, Planner и Execution останутся (ADR-0006).
- `Limit` и `Offset` входят в AST. План берёт их оттуда, а не из конфигурации.
- `ValidatedQuery` — тот же AST, где у каждого `Expression` указан вычисленный тип, а у каждой переменной — вид значения (элемент или скаляр). Planner принимает только `ValidatedQuery`.

## 2.7. Логический план и исполнитель

```fsharp
type PlanOperator =
    | Source of ElementType
    | Expand of variable: VariableName * origin: VariableName * axis: Axis * name: string option
    | Compute of VariableName * TypedExpression            // let
    | Filter of TypedExpression
    | Sort of (TypedExpression * descending: bool) list
    | Aggregate of Projection
    | Project of Projection
    | Offset of int
    | Limit of int
```

- План — последовательность операторов. Исполнитель читает его по требованию: каждый оператор берёт кортежи окружения у предыдущего, когда они нужны, и не собирает весь поток в памяти.
- Вычисление выражений ничего не знает о хранилище и тексте. Для навигации исполнитель просит у контекста шаг, а контекст превращает его в пакетный вызов порта.
- Лимиты проверяются между операциями: число строк источника, глубина, общее число шагов, таймаут и отмена. При превышении выдаётся ошибка `MQ403` или `MQ404`, результат молча не обрезается.
- В v0.1 фильтры не передаются в хранилище: `where` выполняется в исполнителе. Это осознанное ограничение. Передача фильтров в хранилище станет первой оптимизацией, когда станут известны возможности Metagraph API. Другие оптимизации делаются только после того, как есть корректная базовая версия, и подтверждаются измерениями в тесте.

## 2.8. Проверка корректности

Семантическая проверка структурная (ADR-0003): схемы хранилища в v0.1 нет, поэтому проверяется то, что видно из текста запроса.

До выполнения проверяются:

- переменные: объявлены, видны, не объявлены повторно;
- имена функций и число аргументов;
- аргументы шагов навигации: направление, строковые литералы типов;
- совместимость типов в сравнениях и арифметике над литералами;
- форма `return`: агрегатные и построчные поля не смешиваются;
- объявление внешних переменных и наличие переданных значений;
- `limit` и `offset`: неотрицательные целые литералы.

Во время выполнения выдаются ошибки:

- несовместимые типы в сравнении или арифметике (`MQ400`, `MQ401`);
- агрегат нечислового значения (`MQ402`);
- обращение к свойству у скаляра (`MQ400`).

Имена свойств не проверяются: `$x.Unknown` даёт `NullValue`. Проверка имён появится вместе с контрактом схемы хранилища, если команда ядра его предоставит. Пока неизвестное имя свойства ошибкой не считается.

## 2.9. Контракт API

Контракт версионирован и публикуется в OpenAPI (ADR-0004).

| Метод и путь | Назначение |
|---|---|
| `POST /api/v1/query` | выполнить запрос |
| `GET /api/v1/examples` | список сохранённых примеров: id, название, текст запроса, значения параметров |
| `GET /health/live` | процесс работает |
| `GET /health/ready` | хранилище доступно |
| `GET /openapi/v1.json` | документ OpenAPI |
| `GET /` | песочница (статические файлы из `wwwroot`) |

Запрос:

```json
{
  "query": "declare variable $course external;\nfor $s in elements(\"Student\")\nwhere $s.Course = $course\nreturn { id: $s.Id, name: $s.Name }",
  "parameters": { "course": 2 }
}
```

Успех, код `200`:

```json
{
  "ok": true,
  "columns": ["id", "name"],
  "rows": [["s-1", "Иванов"]],
  "diagnostics": [],
  "rowLimit": 1000,
  "timingsMs": { "total": 3, "parse": 0, "validate": 0, "plan": 0, "execute": 3 }
}
```

Ошибка в запросе, код `422`:

```json
{
  "ok": false,
  "columns": [],
  "rows": [],
  "diagnostics": [
    {
      "code": "MQ300",
      "severity": "error",
      "message": "Неизвестная переменная '$x'.",
      "start": { "line": 2, "column": 7 },
      "end": { "line": 2, "column": 9 }
    }
  ],
  "rowLimit": 1000
}
```

Коды состояния:

| Код | Когда |
|---|---|
| `200` | запрос выполнен, в том числе с пустым результатом |
| `400` | тело не является JSON или не соответствует схеме запроса |
| `413` | тело больше лимита |
| `422` | лексические, синтаксические, семантические ошибки и ошибки выполнения |
| `503` | хранилище недоступно или не ответило вовремя (`MQ5xx`), с заголовком `Retry-After` |
| `500` | внутренняя ошибка (`MQ900`); в теле только `correlationId`, подробности в журнале |

Значения в JSON:

| Значение | JSON |
|---|---|
| `StringValue` | строка |
| `IntegerValue`, `DecimalValue` | число |
| `BooleanValue` | логическое |
| `DateTimeValue` | строка ISO 8601 |
| `NullValue` | `null` |
| `Object` | объект, порядок полей сохранён |

DTO — плоские F#-записи без размеченных объединений и `option`. `System.Text.Json` сериализует их без специальных конвертеров, а клиент на C# генерируется из OpenAPI. Преобразование `QueryValue` и `Diagnostic` в такие записи вынесено в `MetaQuery.Application/QueryContracts.fs`; им пользуются Api и CLI. Так выполнена рекомендация задания про «C# DTO»: контрактом взаимодействия становится OpenAPI (ADR-0001).

Обработчик эндпоинта не содержит правил языка и не обращается к хранилищу. Он вызывает `IMetaQueryEngine` из `MetaQuery.Application`.

## 2.10. Песочница и CLI

Песочница написана на Fable + Feliz (ADR-0001) и лежит в одном проекте `MetaQuery.Web`:

- Песочница знает о API только то, что описано в JSON-контракте. Доступ к нему идёт через интерфейс `IApiClient`.
- У `IApiClient` две реализации: `HttpApiClient` и `FakeApiClient`. `FakeApiClient` отдаёт готовые ответы из `examples/expected/<имя>.json` — тех же файлов, что используют golden-тесты. Поэтому песочницу можно собрать ещё до появления API.
- Monaco подключается в одном модуле `MonacoInterop.fs`. Остальной код F# к Monaco не обращается и правил языка не содержит.
- `npm run build` кладёт сборку в `src/MetaQuery.Api/wwwroot/` (каталог исключён из git). Api раздаёт песочницу на `/`: один контейнер, без CORS. Для разработки есть Vite dev server с прокси к Api.

CLI `mq` — первый потребитель `IMetaQueryEngine`:

```text
mq run --file examples/queries/students-course.mq --fixture examples/graph.fixture.json
mq run --query 'for $s in elements("Student") return { name: $s.Name }' --fixture examples/graph.fixture.json
mq run --file query.mq --provider metagraph --url http://metagraph-api:8080 --param course=2
```

CLI нужен для сквозной проверки на каждом этапе, для тестов и как запасной вариант демонстрации.

## 2.11. Логирование, устойчивость, лимиты

- Журналы структурированные, через `ILogger`. Текст запроса целиком не пишется: пишутся его хеш, длина и код результата.
- Correlation ID берётся из заголовка `X-Request-Id` или создаётся. Он попадает в каждую запись журнала, в трассировку и в тело ответа `500`.
- OpenTelemetry: трассировка (span на запрос с атрибутами: код результата, хранилище, число строк, длительность этапов) и метрики (`metaquery_queries_total{code}`, `metaquery_query_duration_ms`). Экспорт OTLP включается, только если задан `OpenTelemetry:Endpoint`.
- Health: `live` проверяет процесс, `ready` делает лёгкий вызов хранилища.
- Отмена: `RequestAborted` передаётся в порт на всех уровнях.

Лимиты (`MetaQuery:Limits`, значения по умолчанию):

| Параметр | По умолчанию |
|---|---|
| `MaxQueryChars` | 20 000 |
| `MaxAstDepth` | 64 |
| `MaxSourceRows` | 10 000 |
| `MaxDescendantDepth` | 32 |
| `NavigationBatchSize` | 200 |
| `MaxRows` | 1 000 |
| `ExecutionTimeoutSeconds` | 10 |
| `MaxRequestBodyBytes` | 65 536 |
| `MaxParameters` | 32 |

`limit` в запросе не может поднять `MaxRows`. Если `MaxRows` превышен, выдаётся `MQ403` с подсказкой добавить `limit` или уточнить фильтр.

## 2.12. Правила для ревью

Замечание в ревью блокирует изменение, если нарушено хотя бы одно правило.

- Грамматика v0.1 записана в одном документе (`06_LANGUAGE_SPEC.md`) и проверяется golden-набором.
- AST, `ValidatedQuery` и логический план — разные типы.
- Нельзя выполнять выражения через `eval`, Reflection или генерацию кода.
- Нельзя собирать текст запроса или запрос к хранилищу склейкой пользовательских данных. Параметры идут только как типизированные значения.
- Нельзя повторять шаблон учебного `report.xql`, где запрос собирается через `concat` и выполняется через `util:eval`. Для того же сценария в MetaQuery есть внешние переменные.
- Нельзя использовать `obj`, `Map<string,obj>` или универсальный JSON во внутренних типах.
- Нельзя глотать исключения, превращать ошибку в `None` без диагностического кода или подменять недоступное хранилище пустым результатом.
- Нельзя молча обрезать результат: превышение лимита — ошибка.
- Нельзя добавлять скрытый запасной синтаксис или подставлять другое хранилище, когда выбранное дало ошибку.
- Нельзя писать типы данных хранилища вручную в обход SDK или OpenAPI ядра.
- Нельзя смешивать журналирование, HTTP и правила языка в одном модуле.
- Каждое хранилище проходит один и тот же набор контрактных тестов.
- Каждый новый оператор получает тип AST, правило проверки, оператор плана, реализацию в исполнителе, тесты и пример до того, как попадает в грамматику.
- Неподдерживаемая конструкция отклоняется с кодом `MQ202` и понятным сообщением. Парсер не пропускает неизвестные токены и не игнорирует конец запроса.
- Если для задачи не хватает контракта, исполнитель останавливается и оформляет `BLOCKED`. Расширять контракт самостоятельно нельзя.
- README и справочник не обещают функцию, у которой нет теста.

## 2.13. Паттерны из задания

В задании перечислены паттерны, которые должна показать защита.

| Паттерн | Где находится |
|---|---|
| Pipeline | конвейер `Lexer → Parser → … → Executor` в `QueryService` |
| Interpreter | `PlanExecutor` над `LogicalPlan` |
| Composite | рекурсивный AST: `Expression` и `QueryValue` |
| Visitor | функции свёртки по `Expression` в `TypeChecker` и `ExpressionEvaluator` |
| Strategy | реализации `IGraphRepository` и `IApiClient`, которые выбираются в composition root |
| Specification | правила проверки в Semantics: отдельные предикаты, каждый возвращает список диагностик |

## 2.14. Перечень ADR

| ADR | Решение | Статус |
|---|---|---|
| ADR-0001 | Стек и версии: .NET 10 LTS, F#, FParsec, ASP.NET Core Minimal API, xUnit, Fable + Feliz, System.Text.Json | Зафиксировано |
| ADR-0002 | Доступ к хранилищу: свой порт `IGraphRepository`, адаптер к Metagraph API / SDK, InMemory для тестов и демо | Предположение до ответа команды ядра |
| ADR-0003 | Проверка корректности без схемы; правила для null | Зафиксировано |
| ADR-0004 | Публичный контракт: REST + OpenAPI, `IMetaQueryEngine`, внешние переменные вместо подстановки текста | Зафиксировано |
| ADR-0005 | Размещение в репозитории платформы | Предположение до ответа интеграционной платформы |
| ADR-0006 | Статус синтаксиса: черновик до получения выданного синтаксиса; правила соответствия XQuery | Предположение |
| ADR-0007 | Тестовая стратегия: xUnit, golden-набор, общий набор контрактных тестов хранилищ | Зафиксировано |
