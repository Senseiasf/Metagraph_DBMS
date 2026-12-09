# 2. Архитектура MetaQuery

Архитектура модуля строится на строгих границах проектов, явной типизации каждого этапа конвейера, отсутствии `eval`/Reflection/`obj` и детерминированной обработке ошибок.

## 2.1. Место модуля в платформе

По `mg_architect_v1.pdf` MetaQuery — функциональный модуль, вызываемый через API Gateway / Web API и обращающийся к центральному хранилищу через Metagraph API / SDK. Им пользуются веб-портал, модуль отчётов, LLM-агенты (.NET) и Python SDK.

У MetaQuery два публичных входа:
1. **REST + OpenAPI (`/api/v1/query`)** — основной контракт для портала, шлюза и других языков.
2. **Публичный .NET-интерфейс `IMetaQueryEngine`** — для модулей платформы на .NET.

В интеграционном срезе `feat/task2` (`8c8e381`) HTTP API и CLI настроены на `InMemory`. Файл [`docs/api/openapi.json`](api/openapi.json) описывает входной API MetaQuery, а [`API/Metagraph_Storage_OpenAPI.yaml`](../API/Metagraph_Storage_OpenAPI.yaml) описывает HTTP-контракт центрального хранилища для будущего адаптера. Подключение `Metagraph` в `3.1A` / `3.1B` и проверка общего набора контрактных тестов в `3.1C` остаются условиями готовности провайдера.

## 2.2. Граф проектов и границы модулей

Все общие типы (домен, AST, `ValidatedQuery`, `LogicalPlan`, `IGraphRepository`, `IMetaQueryEngine`, плоские DTO) располагаются в **`MetaQuery.Core`**.

```text
                        MetaQuery.Core (общие контракты)
         ┌──────────────┬──────────────┬──────────────┬──────────────┐
         ↓              ↓              ↓              ↓              ↓
  MetaQuery.Syntax  Semantics+    Execution    Storage.InMemory  Storage.Metagraph
                    Planner
         └──────────────┴──────────────┴──────────────┴──────────────┘
                                       ↓
                             MetaQuery.Application (QueryService)
                              ┌────────┴────────┐
                              ↓                 ↓
                        MetaQuery.Cli     MetaQuery.Api (composition root)
                                                ↑ (только HTTP/JSON)
                                          MetaQuery.Web (React + TS + Vite)
```

**Ограничения зависимостей (проверяются тестом `MetaQuery.ArchitectureTests`):**
- `MetaQuery.Core` не зависит ни от одного проекта и не использует FParsec, ASP.NET Core, HTTP или файловую систему.
- `MetaQuery.Syntax`, `MetaQuery.Semantics`, `MetaQuery.Execution`, `MetaQuery.Storage.InMemory`, `MetaQuery.Storage.Metagraph` не ссылаются друг на друга — только на `MetaQuery.Core`.
- `MetaQuery.Web` не содержит парсера или правил языка — только отображает ответ API и подсвечивает диапазоны `start`/`end` в Monaco.

## 2.3. Контракты `MetaQuery.Core`

### Доменная модель (`Identifiers.fs`, `Values.fs`, `Domain.fs`)

```fsharp
type ElementId = ElementId of string
type RelationId = RelationId of string
type ElementType = ElementType of string
type RelationType = RelationType of string
type PropertyName = PropertyName of string

type Direction = Outgoing | Incoming | AnyDirection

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

Сравнения и арифметика реализуются в одном модуле — `MetaQuery.Core/ValueOps.fs`:
- `tryCompare`: общий порядок для `order by`, `min`, `max`, `=`/`!=` (`int64` приводится к `decimal`, `NullValue` — наибольшее значение).
- `tryCompareOrder`: для `<`, `<=`, `>`, `>=` (любой операнд `NullValue` даёт `false`, несовместимые типы — `Error`).
- `tryArithmetic`: для `+`, `-`, `*`, `div`, `mod` (`Integer div Integer` даёт `DecimalValue`, деление на ноль и `NullValue` дают `Error`).

### Результат и диагностика (`Results.fs`, `Diagnostics.fs`)

```fsharp
type QueryValue =
    | Scalar of PropertyValue
    | Object of (PropertyName * QueryValue) list

type ColumnName = ColumnName of string
type Row = QueryValue list
type QueryResult = { Columns: ColumnName list; Rows: Row list }

type SourcePosition = { Line: int; Column: int } // с 1, UTF-16
type SourceSpan = { Start: SourcePosition; End: SourcePosition; Length: int }
type DiagnosticSeverity = Error | Warning
type DiagnosticCode = DiagnosticCode of string   // "MQ100".."MQ900"
type Diagnostic = {
    Code: DiagnosticCode
    Severity: DiagnosticSeverity
    Message: string
    Span: SourceSpan option
}
```

### Порт хранилища (`Storage.fs`)

```fsharp
type PageLimit = PageLimit of int // > 0

type StorageError =
    | ProviderUnavailable of endpoint: string * inner: exn
    | ProviderTimeout of endpoint: string
    | ProviderRejected of statusCode: int * details: string
    | InvalidProviderResponse of endpoint: string * details: string
    | LimitExceeded of name: string * value: int

type StorageResult<'T> = Task<Result<IReadOnlyList<'T>, StorageError>>

type IGraphRepository =
    abstract GetElementsByType : ElementType * PageLimit * CancellationToken -> StorageResult<Element>
    abstract GetElementsByIds : IReadOnlyList<ElementId> * CancellationToken -> StorageResult<Element>
    abstract GetRelations : IReadOnlyList<ElementId> * RelationType option * Direction * PageLimit * CancellationToken -> StorageResult<Relation>
    abstract GetChildren : IReadOnlyList<ElementId> * ElementType option * PageLimit * CancellationToken -> StorageResult<Element>
    abstract GetDescendants : ElementId * ElementType option * maxDepth: int * PageLimit * CancellationToken -> StorageResult<Element>
```

Методы `GetElementsByIds`, `GetRelations`, `GetChildren` принимают списки ID. Исполнитель группирует входные кортежи навигации по `NavigationBatchSize` (200). Для `neighbors` пачка может требовать чтения связей и отдельного пакетного чтения их конечных элементов. Для `descendants` порт принимает один корень. В пределах пачки запрос выполняется один раз для каждого уникального корня, результат используется для всех его кортежей.

#### Сопоставление порта с OpenAPI хранилища

Таблица опирается на опубликованный контракт Metagraph Central Storage API `1.0.0`. Способ вызова и семантику в правом столбце нужно подтвердить на сервисе или согласованном стабе, прежде чем закреплять их в клиенте и общих контрактных тестах.

| Операция порта | Что описывает OpenAPI | Что проверить для адаптера |
| :--- | :--- | :--- |
| `GetElementsByType` | `POST /api/v1/query/structured` принимает `elementType`, `skip`, `take`, `revision` и возвращает `elements`, `totalCount` и `revision`. | Уточнить стабильный порядок страниц на одной ревизии и условия, при которых `totalCount` позволяет определить превышение `PageLimit`. |
| `GetElementsByIds` | Есть `GET /api/v1/elements/{id}` для одного ID и фильтр `$id` с оператором `in` у структурированного запроса. | Подтвердить JSON-представление списка `GepId` для `in` либо согласовать пакетную операцию. Отсутствующий ID пропускается, а отказ хранилища возвращается как `StorageError`. |
| `GetRelations` | `includeLinks` возвращает входящие и исходящие связи элемента. `LinkDto` содержит `kind`, `fromId`, `toId`, `active`, порты и ревизию. | Подтвердить пакетное чтение с направлением и фильтром типа, правила дедупликации для `any` и устойчивый идентификатор связи. `LinkDto` не содержит аналога `RelationId` и карты свойств. |
| `GetChildren` | `includeChildren` возвращает ID детей. У структурированного запроса есть направление `children` и фильтр `targetType`. | Подтвердить пакетный ответ, где для каждого результата можно восстановить ID исходного родителя. Уточнить кратность `Contains`, поскольку у `Element` есть один `ParentId`. |
| `GetDescendants` | `GET /api/v1/elements/{id}/subgraph` поддерживает `followContainment` и `followEdges`, глубина одного запроса ограничена `1..10`. У структурированного обхода есть `maxDepth` с отдельно документируемой семантикой. | Согласовать способ поддержать лимит MetaQuery `32` по умолчанию. Варианты для проверки — обход через `query/structured` или обход по уровням с фиксацией ревизии. Корневой ID исключается из результата, повторные ID дедуплицируются. Если есть потомки за разрешённой глубиной, возвращается `LimitExceeded("MaxDescendantDepth", ...)` → `MQ404`. |

В адаптере `GepId` представляется строкой и сохраняет точность `uint64`. `MetagraphElementDto.type` соответствует прикладному `ElementType`. Атрибуты `bool`, `int64`, `decimal`, `string` и `dateTime` сопоставляются с `PropertyValue`. Для остальных вариантов `TypedLiteralDto` и явного `null` нужна согласованная политика. Отсутствующее свойство по правилам MetaQuery вычисляется в `null`.

Если одна операция порта требует нескольких чтений, адаптер должен обеспечить для них одну ревизию. Контрактные тесты должны различать пустой успешный результат, превышение лимита и отказ провайдера. Критерий готовности — одинаковые результаты общего набора тестов `InMemoryGraphRepository` и `MetagraphRepository` на согласованном стабе и проверка стыка с ядром при доступности стенда.

Сравнение реальных снимков ядра требует единой `revision` на всех шагах каждого запроса. В сигнатурах `IGraphRepository` поля ревизии пока нет. Способ передачи контекста снимка согласуется при подключении провайдера. Сравнение двух локальных fixture допускается через два независимых запуска InMemory.

### AST, ValidatedQuery и LogicalPlan (`Ast.fs`, `Plan.fs`)

```fsharp
type VariableName = VariableName of string
type FunctionName = FunctionName of string

type BinaryOperator =
    | Equal | NotEqual | Less | LessOrEqual | Greater | GreaterOrEqual
    | Add | Subtract | Multiply | Divide | Modulo | And | Or

type UnaryOperator = Not | Negate

type Expression =
    | Literal of PropertyValue * SourceSpan
    | Variable of VariableName * SourceSpan
    | Property of Expression * PropertyName * SourceSpan
    | FunctionCall of FunctionName * Expression list * SourceSpan
    | Binary of BinaryOperator * Expression * Expression * SourceSpan
    | Unary of UnaryOperator * Expression * SourceSpan
    | ObjectLiteral of (PropertyName * Expression) list * SourceSpan

type Axis = Children | Descendants | Outgoing | Incoming | AnyDirection

type Source =
    | RootElements of ElementType * SourceSpan
    | Step of origin: VariableName * axis: Axis * name: string option * SourceSpan

type Clause =
    | ForClause of variable: VariableName * source: Source * span: SourceSpan
    | LetClause of variable: VariableName * expr: Expression * span: SourceSpan

type OrderItem = { Expression: Expression; Descending: bool; Span: SourceSpan }
type Projection =
    | ObjectProjection of (PropertyName * Expression) list
    | ValueProjection of Expression

type QueryAst = {
    Prolog: (VariableName * SourceSpan) list
    Clauses: Clause list
    Where: Expression option
    OrderBy: OrderItem list
    Return: Projection * SourceSpan
    Limit: (int * SourceSpan) option
    Offset: (int * SourceSpan) option
    Span: SourceSpan
}
```

- `ValidatedQuery` хранит проверенный `QueryAst`, таблицу типов переменных (`ElementVar | ScalarVar`) и флаг `IsAggregate: bool`.
- Для `let` с прямой ссылкой валидатор переносит вид исходной переменной из текущей области видимости. Это согласует проверку навигации и проекции с `Compute`, который сохраняет привязку элемента при исполнении.
- `SemanticValidator.validateWithContext` принимает `QueryAst`, `Set<VariableName>` с именами переданных параметров и `Limits` текущего запроса. `QueryService` передаёт имена после разбора значений, включая ключи с JSON `null`.
- `LogicalPlan` — список операторов `PlanOperator`: `Source`, `Expand`, `Compute`, `Filter`, `Sort`, `Aggregate`, `Project`, `Offset`, `Limit`.
- Планировщик сохраняет порядок `for` и `let`. Каждый независимый `elements(...)` становится `Source`. Каждый такой оператор связывает элементы со всеми входными кортежами и сохраняет прежние переменные. Операторы `Offset` и `Limit` располагаются после `Project` или `Aggregate`, причём `Offset` выполняется первым.

## 2.4. REST API и плоские DTO

Публичные DTO (`EngineContracts.fs`) — плоские F#-записи без размеченных объединений (DU) и `option` (`string`, `int`, `bool`, массивы, `Dictionary`), чтобы `System.Text.Json` сериализовал их стандартно, а C#/TypeScript-клиенты генерировались напрямую из OpenAPI.

| Метод и путь | Назначение |
| :--- | :--- |
| `POST /api/v1/query` | выполнить запрос (`{ "query": "...", "parameters": { ... } }`) |
| `GET /api/v1/examples` | список сохранённых примеров (`id`, `title`, `query`, `parameters`) |
| `GET /health/live` | процесс запущен |
| `GET /health/ready` | хранилище доступно (лёгкий вызов порта) |
| `GET /openapi/v1.json` | спецификация OpenAPI 3.1 |
| `GET /` | статика веб-песочницы из `wwwroot` |

**Коды ответа HTTP:**
- `200` — запрос выполнен (включая 0 строк).
- `400` — невалидный JSON или нарушена схема запроса.
- `413` — размер тела превышает `MaxRequestBodyBytes`.
- `422` — лексическая, синтаксическая, семантическая ошибка или ошибка выполнения (`MQ1xx–MQ4xx`).
- `503` — хранилище недоступно/таймаут (`MQ5xx`), обязателен заголовок `Retry-After`.
- `500` — внутренняя ошибка (`MQ900`), в теле только `correlationId`.

## 2.5. Лимиты и безопасность (`Limits.fs`)

| Параметр (`MetaQuery:Limits`) | По умолчанию |
| :--- | :---: |
| `MaxQueryChars` | 20 000 |
| `MaxAstDepth` | 64 |
| `MaxSourceRows` | 10 000 |
| `MaxDescendantDepth` | 32 |
| `NavigationBatchSize` | 200 |
| `MaxRows` | 1 000 |
| `ExecutionTimeoutSeconds` | 10 |
| `MaxRequestBodyBytes` | 65 536 |
| `MaxParameters` | 32 |

- Превышение любого лимита возвращает ошибку (`MQ203`, `MQ403`, `MQ404`, `MQ405`), а не тихое обрезание.
- Параметры передаются только через `parameters` и привязываются к `declare variable $x external;`. Склейка пользовательских данных в текст запроса запрещена.
- В логи (`ILogger`) не пишется сырой текст запроса — только SHA-256 хеш, длина, `correlationId`, код результата и тайминги.

## 2.6. Архитектурные паттерны

| Паттерн | Реализация в коде |
| :--- | :--- |
| **Pipeline** | `QueryService`: `Lexer → Parser → SemanticValidator → Planner → PlanExecutor` |
| **Interpreter** | `PlanExecutor` исполняет `LogicalPlan` |
| **Composite** | рекурсивные `Expression` и `QueryValue` |
| **Visitor** | обходы `Expression` в `SemanticValidator` и `ExpressionEvaluator` |
| **Strategy** | подмена `IGraphRepository` (`InMemory` / `Metagraph`) и `IApiClient` (`Fake` / `Http`) |
| **Specification** | независимые правила проверки в `MetaQuery.Semantics`, возвращающие `Diagnostic list` |
