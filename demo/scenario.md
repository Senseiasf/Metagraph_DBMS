# Сценарий демонстрации MetaQuery

Сценарий рассчитан на 5–7 минут. Основной путь: Docker Compose → веб-песочница → REST. Запасной путь: CLI на том же fixture, без Docker и браузера. Ожидаемые результаты взяты из эталонов `examples/expected/` и спецификации `docs/04_LANGUAGE_SPEC.md`.

> **Перед защитой.** ТП сверяет этот сценарий с отчётом QA (`docs/regression-report.md`) на принятом SHA. В показ входят только возможности, которые QA подтвердил. Если шаг не прошёл приёмку, его нужно убрать или заменить запасным путём (раздел 4).

## 1. Подготовка (до показа)

Из корня чистого клона принятого SHA:

```bash
docker compose config
docker compose up --build --detach --wait
curl --fail http://localhost:8080/health/ready
```

Ожидаемый результат: контейнер `metaquery` в состоянии `healthy`, `/health/ready` отвечает `200` и `{"status":"ready","repository":"ok"}`. Веб-песочница открывается на `http://localhost:8080/`. Провайдер хранилища — `InMemory`, данные — `examples/graph.fixture.json` (6 студентов, 3 дисциплины, 3 компьютера).

После показа:

```bash
docker compose down
```

## 2. Основной сценарий в веб-песочнице

| № | Действие | Что видно и что говорить |
| :---: | :--- | :--- |
| 1 | Открыть `http://localhost:8080/`, выбрать пример `students-course` | Запрос о студентах второго курса загружается в редактор. Язык XQuery-подобный: `for` / `where` / `return`, результат — таблица |
| 2 | Нажать «Выполнить» | Колонки `id`, `name`, две строки: `s-1 Иванов`, `s-4 Кузнецова`. Рядом показаны тайминги по этапам (`timingsMs`) |
| 3 | Заменить в запросе `$s.Course` на `$c.Course` и выполнить | Диагностика `MQ300` («переменная не объявлена»); в редакторе подсвечен диапазон на строке 2, колонки 7–9 (`$c`). Таблица пустая. Ошибки возвращаются как данные с точной позицией |
| 4 | Выбрать пример `students-empty-course` | Выполняется успешно, но строк ноль: пустой результат — не ошибка (`ok: true`, `rows: []`) |
| 5 | Выбрать пример `students-missing-rating` | Строка `s-5 Смирнов`, `rating` равен `null`: отсутствующее свойство читается как `null` |
| 6 | Если в списке есть запрос с параметром (например, `external-course`): выполнить с параметром `course = 2` | Тот же результат, что в шаге 2. Данные передаются отдельно от текста запроса — это защита от подстановки текста в запрос |
| 7 | Экспортировать результат в JSON или CSV, если эта возможность принята QA | Результат выгружается в файл |

Список примеров песочница получает с сервера (`GET /api/v1/examples`): в него попадают файлы из `examples/queries/`.

## 3. Тот же сценарий через REST

Показывает, что песочница — обычный клиент API, а контракт описан в OpenAPI.

```bash
# Успешный запрос
curl --fail-with-body \
  --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\")\nwhere $s.Course = 2\nreturn { id: $s.Id, name: $s.Name }", "parameters": {} }' \
  http://localhost:8080/api/v1/query
```

Ожидаемый результат: `200`, `ok: true`, строки `s-1` и `s-4`.

```bash
# Запрос с ошибкой
curl --include \
  --header "Content-Type: application/json" \
  --data '{ "query": "for $s in elements(\"Student\")\nwhere $c.Course = 2\nreturn { id: $s.Id }", "parameters": {} }' \
  http://localhost:8080/api/v1/query
```

Ожидаемый результат: статус `422`, `ok: false`, диагностика `MQ300` с позицией 2:7–2:9. В заголовках и теле — один и тот же `correlationId`.

```bash
# Спецификация контракта
curl --fail http://localhost:8080/openapi/v1.json
```

Что сказать: статусы `200` / `400` / `413` / `422` / `503` (с `Retry-After`) / `500` описаны в `docs/api-reference.md`.

## 4. Запасной сценарий: CLI без Docker и браузера

Используется, если недоступен Docker, сеть или браузер. Те же запросы и тот же fixture. Из корня клона:

```bash
dotnet run --project src/MetaQuery.Cli -c Release --no-build -- run \
  --file examples/queries/students-course.mq \
  --fixture examples/graph.fixture.json
```

Ожидаемый результат: JSON-ответ с `ok: true`, колонками `id`, `name` и строками `s-1`, `s-4`; код возврата `0`.

```bash
dotnet run --project src/MetaQuery.Cli -c Release --no-build -- run \
  --file examples/queries/unknown-variable.mq \
  --fixture examples/graph.fixture.json
```

Ожидаемый результат: `ok: false`, диагностика `MQ300` с позицией 2:7–2:9; код возврата `1`.

Запрос с параметром:

```bash
dotnet run --project src/MetaQuery.Cli -c Release --no-build -- run \
  --query 'declare variable $course external; for $s in elements("Student") where $s.Course = $course return { id: $s.Id, name: $s.Name }' \
  --fixture examples/graph.fixture.json \
  --param course=2
```

Если проект ещё не собран, предварительно выполните `dotnet build MetaQuery.sln -c Release`.

## 5. Вопросы и короткие ответы

| Вопрос | Ответ |
| :--- | :--- |
| Откуда берутся данные? | В демо — `InMemory`-хранилище из `examples/graph.fixture.json`. В платформе порт `IGraphRepository` подменяется адаптером к Metagraph API. Состояние интеграции указывается по отчёту QA |
| Как защищён язык от внедрения текста? | Динамические значения передаются только через `declare variable … external;` и поле `parameters` |
| Что будет при слишком большом запросе или результате? | Сервис возвращает ошибку по лимитам (`MQ203`, `MQ403`, `MQ404`, `MQ405`), результат молча не обрезается |
| Что если хранилище недоступно? | Ответ `503` с `Retry-After`, диагностика `MQ500–MQ503` |
| Что делать, если нужна конструкция XQuery, которой нет в языке? | Её распознаёт и отклоняет `MQ202`; список — в `docs/language-reference.md`, раздел 11 |

## 6. Справочные материалы

- Язык: `docs/language-reference.md`
- REST и подключение: `docs/api-reference.md`
- Архитектура: `docs/02_ARCHITECTURE.md`
- Спецификация v0.1: `docs/04_LANGUAGE_SPEC.md`
