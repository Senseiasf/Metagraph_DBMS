# MetaQuery

MetaQuery — XQuery-подобный язык запросов к метаграфу и модуль его выполнения на F# (.NET 10). Является функциональным модулем многомерно-метаграфовой платформы (`mg_architect_v1.pdf`, раздел «MetaQuery»).

Срок готовности: **утро 11 декабря 2026 года** (код написан, прошёл ревью и регрессию; последний рабочий день — 10 декабря).

## Что умеет язык (v0.1)

Спецификация описана в `docs/04_LANGUAGE_SPEC.md`:

- выбор элементов по типу (`elements("Student")`) и фильтрация по свойствам;
- переходы по связям (`neighbors`) и навигация по вложенности (`children`, `descendants`);
- FLWOR-выражения: `for`, `let`, `where`, `order by`, `return`;
- арифметика (`+ - * div mod`), сравнения, логика (`and`, `or`, `not`);
- агрегаты `count`, `sum`, `min`, `max`;
- функции `contains`, `dateTime`;
- внешние переменные (`declare variable $x external;`) как типизированные параметры;
- `limit` и `offset`.

```text
declare variable $course external;

for $s in elements("Student")
where $s.Course = $course
order by $s.Name ascending
return { id: $s.Id, name: $s.Name }
```

Изменение графа (CRUD/Update), транзакции, `group by`, вложенные FLWOR, пользовательские функции и произвольный XQuery/Cypher/SPARQL в v0.1 не входят и отклоняются с кодом `MQ202`.

## Конвейер обработки запроса

```text
Lexer → Parser → AST → Семантический анализ → ValidatedQuery → Planner → LogicalPlan → Executor ⇄ IGraphRepository → QueryResult
```

На выходе — таблица (`columns` + `rows`) либо список диагностических сообщений (`code`, `severity`, `message`, `start`, `end`).

## Технологический стек

- **Ядро и сервисы:** .NET 10 LTS, F#, FParsec, ASP.NET Core Minimal API, `System.Text.Json`, OpenTelemetry.
- **Веб-песочница:** React + TypeScript + Vite + `@monaco-editor/react`.
- **Тесты:** xUnit, FluentAssertions, `WebApplicationFactory`, golden-тесты.
- **Инфраструктура:** Docker, Docker Compose, GitHub Actions CI.

## Команды проверки

```bash
dotnet restore MetaQuery.sln
dotnet build MetaQuery.sln --configuration Release
dotnet test MetaQuery.sln --configuration Release --no-build
dotnet format MetaQuery.sln --verify-no-changes

cd src/MetaQuery.Web && npm ci && npm run build && cd ../..

docker compose config
docker compose up --build --detach --wait
curl --fail http://localhost:8080/health/ready
curl --fail --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\") return { name: $s.Name }", "parameters": {} }' \
  http://localhost:8080/api/v1/query
docker compose down
```

## Карта документации

| Файл | Содержание |
| :--- | :--- |
| `docs/01_PROJECT_PLAN.md` | план по 4 этапам (`1.1A`–`4.3C`), роли, критерии приёмки, критический путь, риски |
| `docs/02_ARCHITECTURE.md` | архитектура модуля, граф проектов, F#-контракты `MetaQuery.Core`, REST/OpenAPI, лимиты, паттерны |
| `docs/03_PHASE_1_TASKS.md` | детальная разбивка Этапа 1, описание задач, зоны владения файлами и промпты |
| `docs/04_LANGUAGE_SPEC.md` | спецификация языка MetaQuery v0.1: лексика, EBNF, правила `null`, коды `MQ100–MQ900`, примеры, fixture |
| `docs/05_REPO_AND_QA.md` | структура репозитория, матрица тестирования, чеклист ревью, сценарий защиты |

## Словарь терминов

Словарь объединяет термины проекта и базовые понятия из учебного пособия «Введение в XML-технологии» (Самохвалов Э. Н., Ревунков Г. И., Гапанюк Ю. Е., 2014).

| Термин | Что это значит |
| :--- | :--- |
| **FLWOR** | основная конструкция XQuery (`For`, `Let`, `Where`, `Order by`, `Return`), формирующая и обрабатывающая поток кортежей |
| **Поток кортежей (tuple stream)** | упорядоченная последовательность наборов связанных переменных, которую порождают `for` и `let`, фильтрует `where` и сортирует `order by` |
| **Пролог (prolog)** | начальная секция запроса перед FLWOR; в MetaQuery v0.1 содержит объявления внешних переменных (`declare variable $x external;`) |
| **Атомарное значение (atomic value)** | неделимое скалярное значение базового типа (`string`, `integer`, `decimal`, `boolean`, `dateTime`, `null`) |
| **Конвейер (pipeline)** | последовательность этапов, через которые проходит запрос: от текста до `QueryResult` |
| **Лексер (lexer)** | лексический анализатор; разбивает исходный текст запроса на токены (ключевые слова, переменные, числа, операторы) |
| **Парсер (parser)** | синтаксический анализатор; проверяет грамматику и строит AST из потока токенов |
| **AST** | абстрактное синтаксическое дерево — структурированное представление разобранного запроса |
| **Семантический анализ** | проверка смысла запроса до выполнения: объявлены ли переменные, корректны ли функции, аргументы и типы литералов |
| **ValidatedQuery** | проверенный запрос после семантического анализа с вычисленными видами переменных |
| **Планировщик (Planner)** | преобразует `ValidatedQuery` в `LogicalPlan` — последовательность операций выполнения |
| **Исполнитель (Executor)** | выполняет `LogicalPlan`, вычисляет выражения и запрашивает данные через порт хранилища |
| **Порт (`IGraphRepository`)** | внутренний интерфейс доступа к хранилищу, изолирующий ядро от конкретной реализации БД |
| **Стаб (stub) / Заглушка (mock)** | упрощённая тестовая реализация внешнего сервиса (`MetagraphStub`) или клиента API (`FakeApiClient`) |
| **Fixture** | заранее подготовленный демонстрационный и тестовый набор данных (`examples/graph.fixture.json`) |
| **Golden-тест** | тест, который запускает запрос из `examples/queries/` и сверяет результат с эталоном в `examples/expected/` |
| **Диагностика (Diagnostic)** | структурированное сообщение об ошибке: код (`MQ100–MQ900`), серьёзность, текст и диапазон `start`/`end` |
| **DTO** | плоские структуры данных для сериализации в JSON и обмена через HTTP API |
| **OpenAPI** | формальная машиночитаемая спецификация REST API (`docs/api/openapi.json`) |
| **Composition root** | точка сборки зависимостей (`Program.fs`), где выбирается конкретное хранилище и конфигурация |