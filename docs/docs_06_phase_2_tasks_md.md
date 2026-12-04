# 6. Этап 2: Задачи, зоны владения и промпты (до 5 декабря)

**Цель этапа:** реализовать язык MetaQuery v0.1 целиком на `InMemory`-хранилище, поднять REST API (`MetaQuery.Api`), собрать веб-песочницу (`MetaQuery.Web`) и упаковать весь стек в Docker Compose.

## Подготовка и порядок интеграции

1. **База кода.** Каждый участник выполняет `git fetch origin` и создаёт свою рабочую ветку командой `git switch -c <имя-ветки> origin/feat/task1`. ТЛ назначает общую интеграционную ветку второй волны от той же базы. `docs/plan` служит источником задания и документации.
2. **База документации.** ТЛ передаёт участникам хеш коммита `docs/plan` с этим заданием, общим планом, снимком `docs/api/openapi.json` от БЭ3 и матрицей `docs/testing.md` от QA. БЭ3, ФР, QA и техпис используют этот срез как общий источник контрактов и критериев приёмки.
3. **Сверка OpenAPI.** БЭ3, ФР и техпис берут контракт из указанного ТЛ коммита. Для локальных API-тестов из чистого клона после `git fetch origin docs/plan` создайте каталог `docs/api` и извлеките снимок командой `git show "$DOCS_REVISION:docs/api/openapi.json" > docs/api/openapi.json`, где `DOCS_REVISION` — согласованный хеш. ТЛ записывает этот SHA в `env.DOCS_REVISION` в `.github/workflows/ci.yml` и настраивает получение коммита и извлечение снимка до тестов. При отсутствии снимка проверка контракта должна завершаться ошибкой. Снимок для сверки остаётся в `docs/plan`. Работающий сервис генерирует `/openapi/v1.json` из своих эндпоинтов.
4. **Изменения документов.** QA и техпис передают ТЛ правки матрицы и API-референс для отдельного обновления `docs/plan`. Подготовленные для работы копии документов остаются локальными в ветках кода.
5. **Общие точки интеграции.** Сначала АР и БЭ3 согласуют вход валидатора для `MQ307` и `MQ203`, а ТЛ добавляет общие зависимости. БЭ1, АР и БЭ2 могут выполнять свои unit-тесты параллельно. ТЛ подключает новые файлы тестов по мере их появления перед общим прогоном. Для сквозной проверки сначала объединяют парсер, валидатор и исполнитель с правкой `QueryService`, затем публикуют пары запросов и эталонов. Для проверки Docker и браузера нужны объединённые API и фронтенд.

## Общий блок контекста (вставлять в начало каждого промпта)

```text
Проект MetaQuery — XQuery-подобный язык запросов к метаграфу (.NET 10, F#, xUnit; песочница: React + TS + Vite + Monaco).
Конвейер: Lexer → Parser → AST → Semantics → ValidatedQuery → Planner → LogicalPlan → Executor ⇄ IGraphRepository → QueryResult.
Ошибки возвращаются как данные (Diagnostic: code, severity, message, start, end; строки и колонки с 1).
Создавай рабочую ветку от origin/feat/task1 по инструкции в разделе «Подготовка и порядок интеграции».
Перед началом прочитай AGENTS.md из ветки кода, docs/02_ARCHITECTURE.md и docs/04_LANGUAGE_SPEC.md из согласованного среза docs/plan.
ЗАПРЕЩЕНО: eval, Reflection, склейка текста запроса, obj/JsonDocument во внутренних типах, глобальное изменяемое состояние, тихое обрезание результата, пустой список вместо StorageError.
Меняй ТОЛЬКО файлы из своего списка Owned files. Если контракта в MetaQuery.Core не хватает — остановись и опиши BLOCKED.
Сборка должна проходить с 0 предупреждений (TreatWarningsAsErrors).
```

## Поток 2.1 — Полный язык v0.1

### Задача 2.1A (БЭ1) — Полный парсер v0.1 и `ExpressionEvaluator`

**Что нужно сделать человеку:**

1. Дописать `Parser.fs` на FParsec по всей грамматике из `docs/04_LANGUAGE_SPEC.md` (раздел 4.4): пролог `declare variable $x external;`, чередующиеся `for` и `let`, все 4 источника (`elements`, `neighbors`, `children`, `descendants`), `where`, `order by`, `return` (объект, вложенные объекты и скалярное/агрегатное выражение), `limit`, `offset`.

2. Реализовать корректные приоритеты операторов (`or` → `and` → `not` → сравнения без ассоциативности → `+ -` → `* div mod` → унарный `-` → `.`) и явное отклонение неподдерживаемых конструкций (`group by`, `if/then/else`, `some/every`, `at $pos`, `as xs:...`, `eq/ne/lt/le/gt/ge`, `@attr`, `update`, `import module`) с кодом `MQ202`.

3. Держать все лексические и синтаксические правила изолированными внутри `MetaQuery.Syntax`, чтобы при получении итоговой лексики от преподавателя не пришлось трогать остальные проекты.

4. Дописать `ExpressionEvaluator.fs`: все бинарные и унарные операторы (только через `Core.ValueOps`), функции `contains` и `dateTime`, объектные литералы и строгую проверку типов (`MQ400`, `MQ401`).

5. Покрыть оба модуля тестами в `MetaQuery.Syntax.Tests` и `tests/MetaQuery.Execution.Tests/ExpressionEvaluatorTests.fs`.

Общий `MetaQuery.Execution.Tests.fsproj` редактирует ТЛ в `2.2B`. Согласуй с ним включение нового файла до проверки тестов в общей ветке.

* **Owned files:** `src/MetaQuery.Syntax/*`, `src/MetaQuery.Execution/ExpressionEvaluator.fs`, `tests/MetaQuery.Syntax.Tests/*`, `tests/MetaQuery.Execution.Tests/ExpressionEvaluatorTests.fs`.

* **Не трогать:** `src/MetaQuery.Execution/PlanExecutor.fs`, `src/MetaQuery.Execution/Environment.fs`, `src/MetaQuery.Core/*`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ1. Прочитай docs/04_LANGUAGE_SPEC.md целиком и src/MetaQuery.Core/Ast.fs, ValueOps.fs.
Реализуй полный парсер v0.1 и полный вычислитель выражений:
1. MetaQuery.Syntax/Parser.fs (FParsec):
   - Полная грамматика из раздела 4.4: prolog (declare variable $x external;), чередующиеся for и let, все источники (elements, neighbors с 2 и 3 аргументами, children с 1 и 2, descendants с 1 и 2), where, order by (несколько ключей, ascending/descending), return (объект, вложенные объекты, скалярное выражение), limit, offset.
   - Приоритеты: or < and < not < сравнения (не ассоциативны: a = b = c → MQ200) < + - < * div mod < унарный - < . (доступ к свойству).
   - Пустой объект {} → MQ200. Строгий EOF в конце.
   - Явное распознавание и отклонение с кодом MQ202 и понятным сообщением на русском: group by, if/then/else, some/every, cast, instance of, typeswitch, eq/ne/lt/le/gt/ge, at $pos, as xs:..., @attr, update, import module, несколько переменных в одном for через запятую.
   - У каждого узла AST должен быть точный SourceSpan.
   - Для MQ308 передавай отрицательные целые limit/offset, представимые как int, в AST. Десятичную запись и выход за пределы int отклоняй при разборе с MQ308. В тестах парсера проверь переполнение Int32.
2. MetaQuery.Execution/ExpressionEvaluator.fs:
   - Вычисление всех выражений AST (кроме агрегатов — их считает PlanExecutor): Literal, Variable, Property (Id, Type, свойства элемента; отсутствующее → NullValue; свойство у скаляра → MQ400), Binary (=, !=, <, <=, >, >=, +, -, *, div, mod, and, or), Unary (not, -), ObjectLiteral.
   - Сравнения и арифметика — строго через Core.ValueOps. Логика (and, or, not) принимает только BooleanValue, иначе MQ400.
   - Функции contains(str, sub) (если str = NullValue → false) и dateTime(str) (ISO 8601, неверный формат → MQ400).
3. Тесты:
   - MetaQuery.Syntax.Tests: все источники, let, внешние переменные, приоритет not $a = $b, вложенные объекты, limit/offset, все кейсы MQ202 с точными Line/Column.
   - MetaQuery.Execution.Tests/ExpressionEvaluatorTests.fs: арифметика, деление на 0 (MQ401), правила null, contains, dateTime, вложенные объекты.
Проверки:
dotnet test tests/MetaQuery.Syntax.Tests -c Release
dotnet test tests/MetaQuery.Execution.Tests -c Release
```

### Задача 2.1B (АР) — Полная семантика и планировщик

**Что нужно сделать человеку:**

1. Реализовать в `MetaQuery.Semantics` все статические правила из раздела 4.9 спецификации (`MQ300–MQ309`, `MQ203`) в виде независимых предикатов (паттерн Specification).

2. Проверить краевые случаи: смешение агрегатов и неагрегированных полей (`MQ306`), `order by` в агрегатном запросе (`MQ309`), `return $element` (`MQ309`), дубликаты ключей в объекте (`MQ309`), непереданные внешние переменные (`MQ307`), отрицательные `limit`/`offset` (`MQ308`), превышение `MaxAstDepth` (`MQ203`).

3. Дописать `Planner.fs`, чтобы `ValidatedQuery` преобразовывался в полную цепочку операторов `LogicalPlan`: `Source → Expand / Compute → Filter → Sort → Aggregate / Project → Offset → Limit`.

4. Покрыть каждый код `MQ300–MQ309` и `MQ203`, а также все операторы плана unit-тестами в `MetaQuery.Semantics.Tests`.

Согласованный вход валидатора для `2.1B` и `2.2A` — AST, множество имён фактически переданных параметров и `MetaQuery.Core.Limits`. АР реализует проверку, БЭ3 передаёт данные из `QueryService`. Переданное значение JSON `null` считается присутствующим параметром. Неизвестная обычная переменная по-прежнему даёт `MQ300`.

* **Owned files:** `src/MetaQuery.Semantics/*`, `tests/MetaQuery.Semantics.Tests/*`.

* **Не трогать:** `src/MetaQuery.Syntax/*`, `src/MetaQuery.Execution/*`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: архитектор. Прочитай docs/02_ARCHITECTURE.md (раздел 2.3) и docs/04_LANGUAGE_SPEC.md (разделы 4.5, 4.7–4.10).
Реализуй полную семантическую проверку и планировщик:
1. MetaQuery.Semantics/SemanticValidator.fs — отдельные независимые правила (паттерн Specification), возвращающие Diagnostic list:
   - MQ300: неизвестная переменная (включая область видимости: переменная видна только после объявления).
   - MQ301: повторное объявление переменной (в prolog, for или let).
   - MQ302 / MQ303: неизвестная функция / неверное число аргументов (известны: count, sum, min, max, contains, dateTime).
   - MQ304: аргумент neighbors/children/descendants не является ElementVar.
   - MQ305: несовместимые типы литералов в сравнении или арифметике (если оба операнда литералы).
   - MQ306: смешение агрегатов (count/sum/min/max) и неагрегированных переменных кортежа в return.
   - MQ307: объявленная внешняя переменная отсутствует в parameters либо есть переданный ключ без объявления external. Для отсутствующего параметра используй диапазон объявления, для лишнего ключа без позиции в тексте оставь Span = None.
   - MQ308: отрицательный limit или offset. Парсер передаёт отрицательное целое, представимое int, в AST для проверки валидатором. Десятичную запись или число за пределами int парсер отклоняет с MQ308 до построения AST.
   - MQ309: дубликат ключа в объекте, возврат голой ElementVar (return $s) без объекта, либо наличие order by в агрегатном запросе.
   - MQ203: глубина AST превышает Limits.MaxAstDepth из конфигурации запроса.
   - В ValidatedQuery корректно выставляй флаг IsAggregate и таблицу видов переменных.
2. MetaQuery.Semantics/Planner.fs:
   - Принимает только ValidatedQuery.
   - Строит LogicalPlan в порядке: Source → (Expand / Compute по порядку clauses) → Filter (если есть where) → Sort (если есть order by) → Aggregate (если IsAggregate) или Project → Offset → Limit.
3. Тесты в MetaQuery.Semantics.Tests:
   - Минимум по одному тесту на каждый код MQ300–MQ309 и MQ203 с проверкой кода и SourceSpan либо отсутствия позиции по контракту.
   - Тесты на построение полного LogicalPlan для навигации, let, order by, агрегатов и limit/offset.
Проверка: dotnet test tests/MetaQuery.Semantics.Tests -c Release.
```

### Задача 2.1C (БЭ2) — Полный `PlanExecutor` (пакетная навигация, сортировка, агрегаты, лимиты)

**Что нужно сделать человеку:**

1. Реализовать в `PlanExecutor.fs` все оставшиеся операторы `LogicalPlan`:

   * `Expand`: пакетные `neighbors` и `children` с группировкой по `NavigationBatchSize` (200). Для `descendants` текущий порт принимает один корень. Делай один вызов на каждый уникальный корень внутри пачки и используй результат для всех его кортежей.

   * `Compute`: вычисление `let`-переменных.

   * `Sort`: устойчивая сортировка по нескольким ключам (`ascending`/`descending`) через `Core.ValueOps.tryCompare` (`null` — наибольшее значение).

   * `Aggregate`: `count`, `sum`, `min`, `max` (включая вычисление выражений над агрегатами вроде `sum($s.Rating) div count($s.Rating)` и корректную 1 строку на пустой выборке).

   * `Offset` и `Limit`.

2. Проверять `MaxSourceRows` и `MaxRows`, передавать `MaxDescendantDepth` в порт и пробрасывать ошибку глубины. Соблюдать `CancellationToken` во всех операторах и вызовах порта. Таймаут `ExecutionTimeoutSeconds` задаёт существующий `QueryService`, который различает таймаут (`MQ405`) и отмену вызывающей стороны (`MQ406`). Превышение лимита возвращает ошибку.

3. Написать тесты в `tests/MetaQuery.Execution.Tests/PlanExecutorTests.fs`, включая тест со счётчиком вызовов порта (проверка батчинга).

Регистрацию `PlanExecutorTests.fs` в тестовом проекте выполняет ТЛ в `2.2B`.

* **Owned files:** `src/MetaQuery.Execution/Environment.fs`, `src/MetaQuery.Execution/PlanExecutor.fs`, `tests/MetaQuery.Execution.Tests/PlanExecutorTests.fs`.

* **Не трогать:** `src/MetaQuery.Execution/ExpressionEvaluator.fs`, `src/MetaQuery.Syntax/*`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ2. Прочитай docs/02_ARCHITECTURE.md (разделы 2.3, 2.5) и docs/04_LANGUAGE_SPEC.md (разделы 4.5–4.7).
Реализуй полный исполнитель плана в MetaQuery.Execution/PlanExecutor.fs:
1. Внешние переменные: принимай словарь parameters (Map<VariableName, PropertyValue>) и клади их в начальное окружение каждого кортежа.
2. Expand (пакетная навигация):
   - Собирай кортежи пачками по limits.NavigationBatchSize (200).
   - Для Outgoing/Incoming/AnyDirection: один вызов repo.GetRelations на пачку, затем один вызов repo.GetElementsByIds для уникальных целевых ID; размножай кортежи по связям.
   - Для Children: один вызов repo.GetChildren на пачку.
   - Для Descendants: передавай limits.MaxDescendantDepth. Вызывай repo.GetDescendants один раз на уникальный корень внутри пачки и сохраняй все исходные кортежи при разворачивании результата.
3. Compute (let): вычисляй выражение и добавляй переменную в Environment.
4. Sort (order by): устойчивая сортировка по списку ключей через Core.ValueOps.tryCompare (NullValue — наибольшее значение: последний при ascending, первый при descending).
5. Aggregate:
   - count(expr): число кортежей, где expr != NullValue (для ElementVar — все кортежи).
   - sum(expr): только числа (не-число → MQ402); на пустой выборке → 0.
   - min/max(expr): числа, строки или dateTime одного типа (несовместимый тип → MQ402); на пустой выборке → NullValue.
   - Поддержи арифметику над результатами агрегатов в return (например, sum($s.Rating) div count($s.Rating)).
   - На пустой выборке агрегатный запрос всегда возвращает ровно 1 строку.
6. Offset и Limit: применяются после Sort/Project.
7. Лимиты и ошибки:
   - Превышение MaxSourceRows или MaxRows → ошибка MQ403 (НЕ обрезать молча!).
   - Превышение MaxDescendantDepth → MQ404.
   - Пробрасывай входной CancellationToken. Собственный таймер в PlanExecutor не заводи, различение MQ405 и MQ406 остаётся в QueryService.
   - Любой StorageError пробрасывается наверх без подмены на пустой список.
8. Тесты в tests/MetaQuery.Execution.Tests/PlanExecutorTests.fs:
   - При NavigationBatchSize=200 для 150/450 кортежей проверь 1/3 вызова GetRelations или GetChildren. Для descendants проверь, что повторный корень в пачке читается один раз, а результат получают все его кортежи.
   - Проверь агрегаты, пустую выборку, устойчивый порядок с null, превышение лимитов строк и глубины и отмену. Таймаут и маппинг ошибок проверяются в тестах движка задачи 2.2A.
Проверка: dotnet test tests/MetaQuery.Execution.Tests -c Release.
```

## Поток 2.2 — REST API и Docker

### Задача 2.2A (БЭ3) — `MetaQuery.Api` и тесты API

**Что нужно сделать человеку:**

1. Реализовать HTTP-сервис `MetaQuery.Api` на ASP.NET Core Minimal API строго по `docs/api/openapi.json` и разделу 2.4 архитектуры:

   * `POST /api/v1/query` — вызов `IMetaQueryEngine`, возврат `200`, `400`, `413`, `422`, `503` (с заголовком `Retry-After`) или `500` (только `correlationId`).

   * `GET /api/v1/examples` — чтение готовых примеров из `examples/queries/*.mq` и их необязательных файлов `<имя>.params.json`.

   * `GET /health/live` и `GET /health/ready` (проверка доступности `IGraphRepository`).

   * `GET /openapi/v1.json` — публикация OpenAPI 3.1.

   * Раздача статики веб-песочницы из `wwwroot/` на `/`.

2. Подключить в `MetaQuery.Application/QueryService.fs` новый вызов валидатора с параметрами и `Limits` по соглашению `2.1B`. Проверить общий путь CLI и HTTP, включая уже реализованный `--param`. Поддержка `--provider metagraph` относится к `3.3B`.

3. Маппировать ошибку глубины хранилища в `MQ404` и сохранить различение `MQ405` и `MQ406`. Добавить недостающие прямые проверки `QueryService` в `MetaQuery.Api.Tests`. Регрессионный запуск CLI с `--param` проверяет QA в `2.3B`.

4. Написать интеграционные тесты в `MetaQuery.Api.Tests` через `WebApplicationFactory`, включая автоматическую сверку сгенерированного `/openapi/v1.json` с подготовленным снимком. ТЛ добавляет версию `Microsoft.AspNetCore.Mvc.Testing` в центральный файл, БЭ3 подключает пакет в тестовом проекте.

* **Owned files:** `src/MetaQuery.Api/*`, `src/MetaQuery.Application/QueryService.fs`, `tests/MetaQuery.Api.Tests/*`.

* **Не трогать:** `src/MetaQuery.Core/*`, `src/MetaQuery.Web/*`, `Dockerfile`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: бэкендер БЭ3. Прочитай docs/02_ARCHITECTURE.md (разделы 2.4–2.5) и docs/api/openapi.json.
Реализуй MetaQuery.Api и тесты:
1. Configuration.fs — чтение секций MetaQuery:Storage (Provider, FixturePath) и MetaQuery:Limits (дефолты из 2.5).
2. Examples.fs — загрузка списка примеров из examples/queries/*.mq и необязательных <имя>.params.json, без рекурсии. При отсутствии файла параметров отдавай пустой объект.
3. Endpoints.fs — ASP.NET Core Minimal API:
   - POST /api/v1/query: проверка размера тела (413 при превышении MaxRequestBodyBytes), валидация JSON (400), вызов IMetaQueryEngine с HttpContext.RequestAborted. Маппинг результата: ok=true → 200; коды MQ1xx–MQ4xx → 422; коды MQ5xx → 503 + заголовок Retry-After: 5; MQ900 → 500 (в теле только correlationId).
   - GET /api/v1/examples → 200 со списком { id, title, query, parameters }.
   - GET /health/live → 200 { "status": "ok" }.
   - GET /health/ready → лёгкий вызов IGraphRepository; 200 при успехе, 503 при ошибке.
   - GET /openapi/v1.json через Microsoft.AspNetCore.OpenApi.
4. Program.fs — composition root: регистрация InMemoryRepository, QueryService (IMetaQueryEngine), UseDefaultFiles + UseStaticFiles для раздачи wwwroot/ на /.
5. QueryService.fs — передавай валидатору AST, имена параметров и Limits по соглашению с АР. Для ошибки хранения LimitExceeded с именем MaxDescendantDepth возвращай MQ404. Сохрани различение таймаута и отмены.
6. Тесты:
   - Через WebApplicationFactory проверь 200 (students-course), 422 (unknown-variable с позициями), 400 (битый JSON), 413 (большое тело), 503 (ошибка репозитория и Retry-After), 500 (только correlationId), /health/live, /health/ready, /api/v1/examples.
   - Сверь GET /openapi/v1.json с подготовленным снимком. Через общий движок проверь параметры, MQ307 и MQ203. Покрой MQ403–MQ406. Существующие проверки MQ405/MQ406 в MetaQuery.Cli.Tests можно использовать в общей приёмке.
Проверки после подготовки снимка:
dotnet test tests/MetaQuery.Api.Tests -c Release
dotnet test tests/MetaQuery.Cli.Tests -c Release
```

### Задача 2.2B (ТЛ) — `Dockerfile`, `docker-compose.yml` и 12+ готовых примеров

**Что нужно сделать человеку:**

1. Написать multi-stage `Dockerfile`: сборка фронтенда (`MetaQuery.Web` → `dist`), сборка .NET-решения (`MetaQuery.Api`), копирование `dist` в `wwwroot/`, запуск от непривилегированного пользователя (`non-root`) с `HEALTHCHECK` на `/health/ready`.

2. Создать `docker-compose.yml` для сервиса `metaquery` (порт `8080`, `InMemory` с монтированием/копированием `examples/graph.fixture.json`, healthcheck).

3. Подготовить не меньше 12 позитивных примеров с эталонами. После интеграции нужных возможностей перенести каждую готовую пару в `examples/queries/` и `examples/expected/` одним изменением. Для примеров с внешними переменными положить `<имя>.params.json` рядом с запросом.

4. В `MetaQuery.Execution.Tests.fsproj` зарегистрировать оба новых файла тестов после их появления. Добавить централизованную версию `Microsoft.AspNetCore.Mvc.Testing` для .NET 10 и подготовку закреплённого OpenAPI-снимка в CI. Сохранить проверку Fantomas.

* **Owned files:** `Dockerfile`, `.dockerignore`, `docker-compose.yml`, позитивные примеры и их эталоны, `tests/MetaQuery.Execution.Tests/MetaQuery.Execution.Tests.fsproj`, `Directory.Packages.props`, `.github/workflows/ci.yml`.

* **Границы:** узкое исключение к владению `tests/MetaQuery.Execution.Tests/*` в `AGENTS.md` на эту волну — ТЛ редактирует только общий `.fsproj`, чтобы зарегистрировать оба файла. БЭ1 и БЭ2 пишут тесты в своих файлах. Негативные примеры ведёт QA.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: тимлид. Прочитай README.md, docs/04_LANGUAGE_SPEC.md (разделы 4.11–4.12) и docs/05_REPO_AND_QA.md.
1. Создай multi-stage Dockerfile в корне модуля:
   - Stage 1 (web-build): node:22-alpine, npm ci && npm run build в src/MetaQuery.Web (выход в dist/).
   - Stage 2 (dotnet-build): mcr.microsoft.com/dotnet/sdk:10.0, dotnet restore src/MetaQuery.Api и dotnet publish src/MetaQuery.Api -c Release -o /app/publish.
   - Stage 3 (runtime): mcr.microsoft.com/dotnet/aspnet:10.0, непривилегированный пользователь, копирование /app/publish, examples/ и web-build dist в /app/wwwroot, EXPOSE 8080. Проверь, что утилита для HEALTHCHECK действительно доступна в образе.
2. Создай .dockerignore (исключить .git, bin/, obj/, node_modules/, tests/, docs/).
3. Создай docker-compose.yml: сервис metaquery, порт 8080:8080, переменные окружения для InMemory и пути к graph.fixture.json, healthcheck.
4. Дополни examples/queries/ и examples/expected/ до 12+ позитивных примеров (UTF-8 без BOM, LF). Публикуй пары после интеграции нужных возможностей.
5. Зарегистрируй ExpressionEvaluatorTests.fs и PlanExecutorTests.fs в MetaQuery.Execution.Tests.fsproj. Добавь центральную версию Microsoft.AspNetCore.Mvc.Testing в Directory.Packages.props и подготовку закреплённого OpenAPI-снимка в CI.
Проверки на интеграционной ветке:
dotnet test tests/MetaQuery.Execution.Tests -c Release --list-tests
docker compose config
docker compose up --build --detach --wait
```

## Поток 2.3 — Веб-песочница, тесты и документация API

### Задача 2.3A (ФР) — Веб-песочница (`MetaQuery.Web`) на React + TypeScript + Monaco

**Что нужно сделать человеку:**

1. Настроить Vite-проект в `src/MetaQuery.Web/` (`React + TypeScript + @monaco-editor/react`), прописать в `vite.config.ts` прокси `/api` → `http://localhost:8080`. Сборка выходит в `dist/`, который Docker копирует в `wwwroot/`. Сохрани `package-lock.json` для `npm ci`.

2. Реализовать клиент `apiClient.ts` строго по контракту `docs/api/openapi.json` (методы `runQuery` и `getExamples`), с переключением на `fakeApiClient.ts` для локальной разработки без поднятого бэкенда.

3. Собрать интерфейс песочницы:

   * Выбор примера из списка (`GET /api/v1/examples`) с подстановкой текста запроса и параметров.

   * Редактор Monaco с подсветкой по `start`/`end` в координатах UTF-16 с 1. Диагностики без позиции остаются в панели без маркера.

   * Панель параметров (JSON или пары ключ–значение) и кнопка «Выполнить» (`Ctrl+Enter`).

   * Таблица результатов (`columns` + `rows`, вложенные объекты отображаются как форматированный JSON) + строка статуса (`timingsMs`, число строк).

   * Панель диагностик: код (`MQxxx`), позиция `line:column`, сообщение; клик по ошибке переводит курсор в Monaco.

* **Owned files:** `src/MetaQuery.Web/*`.

* **Не трогать:** `src/MetaQuery.Api/*`, `docs/api/openapi.json`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: фронтендер. Прочитай docs/02_ARCHITECTURE.md (раздел 2.4) и docs/api/openapi.json.
Стек: React 19, TypeScript, Vite, @monaco-editor/react. Никакого парсера MetaQuery на клиенте — только работа с HTTP API.
Создай веб-песочницу в src/MetaQuery.Web/:
1. Настройка: package.json, package-lock.json, tsconfig.json, index.html, vite.config.ts (proxy /api → http://localhost:8080, сборка в dist/).
2. src/api/types.ts — TypeScript-типы строго по docs/api/openapi.json (QueryRequest, QueryResponse, Diagnostic, ExampleItem).
3. src/api/client.ts — fetch-клиент для POST /api/v1/query и GET /api/v1/examples. Для 422 и 503 покажи diagnostics из тела, для 400, 413, 500 и сетевых ошибок покажи сообщение. Предусмотри тестовую реализацию клиента для локальной разработки.
4. src/components/QueryEditor.tsx — обёртка над @monaco-editor/react: установка маркеров (monaco.editor.setModelMarkers) по diagnostics (start/end), метод перехода к позиции при клике на ошибку, горячая клавиша Ctrl+Enter для запуска.
5. src/components/ExamplesSidebar.tsx — список примеров, подстановка запроса и параметров.
6. src/components/ParametersPanel.tsx — редактирование JSON-объекта параметров с проверкой валидности JSON перед отправкой.
7. src/components/ResultTable.tsx — таблица по columns и rows (null отображать курсивом, вложенные объекты — компактным JSON), отображение количества строк и timingsMs.totalMs.
8. src/components/DiagnosticsPanel.tsx — список ошибок (код, строка:колонка, текст) с кликом для фокуса в редакторе.
9. src/App.tsx — сборка интерфейса, состояние загрузки, очистка предыдущего результата при новом запуске.
Проверка: cd src/MetaQuery.Web && npm ci && npm run build.
```

### Задача 2.3B (QA) — Негативные примеры и расширение `GoldenTests`

**Что нужно сделать человеку:**

1. Подготовить негативные golden-примеры `MQ100–MQ103`, `MQ200–MQ203`, `MQ300–MQ309` и `MQ400–MQ402`. Для `MQ202` включить `group by`, `if/then/else` и `eq`, для `MQ308` — отрицательное целое и десятичную запись. Переполнение `Int32` проверяет БЭ1 в тестах парсера. Именование файлов — `err-<код>-<суть>.mq` и одноимённый JSON-эталон.

2. Проверить, что каждый негативный пример вызывает ровно одну ожидаемую диагностику, а `MetaQuery.Golden.Tests` сверяет `code`, `start` и `end` (без привязки к тексту сообщения).

3. До готовности обработчиков держать новые запросы вне верхнего уровня `examples/queries/`. На интеграционной ветке после подключения потока 2.1 и `QueryService` публиковать запросы и эталоны парой. Прогнать решение полностью и обновить матрицу `docs/testing.md` из согласованного среза документации.

4. Сверить покрытие `MQ403` и `MQ404` в тестах исполнителя и маппинга движка, `MQ405` и `MQ406` в тестах движка на управляемом репозитории. Добавить CLI-регрессию передачи внешнего параметра через `--param`. Тесты вызовов порта остаются у БЭ2, QA проверяет покрытие и результат общего прогона.

* **Owned files:** негативные запросы `err-*.mq`, их эталоны и файлы параметров, `docs/testing.md`, `tests/MetaQuery.Golden.Tests/*`, `tests/MetaQuery.Cli.Tests/*`.

* **Не трогать:** `src/*`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: QA. Прочитай docs/04_LANGUAGE_SPEC.md (разделы 4.9–4.10) и docs/05_REPO_AND_QA.md (раздел 5.2).
1. По готовности кода опубликуй пары err-<код>-<суть>.mq и ожидаемый JSON для MQ100–MQ103, MQ200–MQ203, MQ300–MQ309 и MQ400–MQ402. Для MQ202 нужны group by, if/then/else и eq, для MQ308 — отрицательное целое и десятичная запись. Каждый файл даёт одну ошибку. Эталон содержит ok: false, columns, rows, диагностику с code и диапазоном start/end. Для диагностики без позиции используй null.
2. Добавь в GoldenTests.fs загрузку parameters из необязательного файла <имя>.params.json рядом с .mq. Формат файла — JSON-объект со значениями параметров. При отсутствии файла передавай пустой объект.
3. Добавь CLI-регрессию передачи внешнего параметра через --param.
4. После общей сборки проверь тесты исполнения и движка для MQ403–MQ406, пакетные вызовы и отметь фактическое покрытие в docs/testing.md.
Проверки:
dotnet test tests/MetaQuery.Golden.Tests -c Release
dotnet test tests/MetaQuery.Cli.Tests -c Release
```

### Задача 2.3C (ТП) — Референс API и руководство по подключению (`docs/api-reference.md`)

> **Примечание:** задача поменялась местами со справочником языка (`docs/language-reference.md`) из Этапа 3. Поскольку преподаватель ещё не выложил итоговые команды и синтаксис языка, писать полный справочник языка сейчас нецелесообразно — вместо этого на Этапе 2 документируется уже зафиксированный контракт REST API и `.NET`-интерфейс, а `docs/language-reference.md` пишется на Этапе 3.

**Что нужно сделать человеку:**

1. Написать `docs/api-reference.md` строго на основе `docs/api/openapi.json` и раздела 2.4 `docs/02_ARCHITECTURE.md`: описание всех эндпоинтов (`POST /api/v1/query`, `GET /api/v1/examples`, `/health/live`, `/health/ready`, `/openapi/v1.json`), форматы запроса и ответа, коды состояния HTTP (`200`, `400`, `413`, `422`, `503` с `Retry-After`, `500` с `correlationId`), примеры вызовов через `curl`.

2. Добавить в `docs/api-reference.md` раздел по подключению MetaQuery из других модулей платформы: вызов через REST API (для Python SDK и портала) и подключение через `.NET`-интерфейс `IMetaQueryEngine` (для модулей отчётов и LLM-агентов), а также таблицу кодов диагностики `MQ100–MQ900` и лимитов.

3. Использовать терминологию архитектуры и спецификации и сверить каждый JSON-пример с согласованным снимком OpenAPI.

* **Owned files:** `docs/api-reference.md`.

* **Не трогать:** `src/*`, `tests/*`, `docs/api/openapi.json`, `docs/04_LANGUAGE_SPEC.md`.

**Промпт для ИИ:**

```text
[Вставь общий блок контекста]
Роль: технический писатель. Прочитай docs/02_ARCHITECTURE.md (разделы 2.1, 2.4, 2.5) и docs/api/openapi.json из согласованного среза docs/plan.
Создай docs/api-reference.md — справочник по REST API и подключению модуля MetaQuery для разработчиков других модулей платформы (портал, отчёты, LLM-агенты, Python SDK):
1. Обзор двух способов интеграции: REST + OpenAPI и публичный .NET-интерфейс IMetaQueryEngine.
2. Подробное описание всех эндпоинтов из docs/api/openapi.json:
   - POST /api/v1/query (схема запроса, передача parameters, примеры успешного ответа 200 и ответа с диагностикой 422);
   - GET /api/v1/examples;
   - GET /health/live и GET /health/ready;
   - GET /openapi/v1.json.
3. Таблица кодов состояния HTTP (200, 400, 413, 422, 503 с Retry-After, 500 с correlationId) и правила обработки ошибок на стороне клиента.
4. Правила сериализации значений в JSON (строка, число, boolean, ISO 8601 dateTime, null, вложенный объект).
5. Готовые примеры вызовов через curl (успешный запрос, запрос с параметрами, запрос с ошибкой).
6. Таблица лимитов (MetaQuery:Limits) и сводная таблица классов кодов диагностики MQ100–MQ900.
Все пути, имена полей и коды должны строго совпадать с docs/api/openapi.json. Не добавляй эндпоинтов или полей, которых нет в контракте.
```

## Критерии приёмки Этапа 2

1. После подготовки снимка OpenAPI `dotnet build MetaQuery.sln -c Release`, `dotnet test MetaQuery.sln -c Release --no-build` и `dotnet fantomas check src tests` проходят на интеграционной ветке. Перед проверкой Fantomas выполняется `dotnet tool restore`. Сборка проходит с 0 ошибок и 0 предупреждений.

2. `MetaQuery.Golden.Tests` проходит на 12+ позитивных и на негативных примерах `MQ100–MQ103`, `MQ200–MQ203`, `MQ300–MQ309`, `MQ400–MQ402`. Лимиты строк и глубины (`MQ403`/`MQ404`) проверяются в тестах исполнения и маппинга движка. Таймаут и отмена (`MQ405`/`MQ406`) проверяются в тестах движка на управляемом репозитории. Тесты со счётчиком подтверждают размер пачки и дедупликацию корней.

3. `MetaQuery.Api.Tests` подтверждает совпадение `/openapi/v1.json` со снимком `docs/api/openapi.json` и все коды ответа (`200/400/413/422/503/500`).

4. `docker compose up --build --detach --wait` поднимает API + веб-песочницу; запросы выполняются в браузере, ошибки подсвечиваются в Monaco.
