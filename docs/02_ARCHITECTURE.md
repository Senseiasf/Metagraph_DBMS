# 2. Архитектура MetaQuery

Архитектура модуля строится на строгих границах проектов, явной типизации каждого этапа конвейера, отсутствии `eval`/Reflection/`obj` и детерминированной обработке ошибок.

## 2.1. Место модуля в платформе

По `mg_architect_v1.pdf` MetaQuery — функциональный модуль, вызываемый через API Gateway / Web API и обращающийся к центральному хранилищу через Metagraph API / SDK. Им пользуются веб-портал, модуль отчётов, LLM-агенты (.NET) и Python SDK.

У MetaQuery два публичных входа:
1. **REST + OpenAPI (`/api/v1/query`)** — основной контракт для портала, шлюза и других языков.
2. **Публичный .NET-интерфейс `IMetaQueryEngine`** — для модулей платформы на .NET.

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

Методы `GetElementsByIds`, `GetRelations`, `GetChildren` принимают списки ID. `PlanExecutor` собирает кортежи пачками по `NavigationBatchSize` (200) и делает 1 вызов порта на пачку вместо N+1 сетевых запросов.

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
- `LogicalPlan` — список операторов `PlanOperator`: `Source`, `Expand`, `Compute`, `Filter`, `Sort`, `Aggregate`, `Project`, `Offset`, `Limit`.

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