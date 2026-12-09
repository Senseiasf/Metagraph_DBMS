# Защита MetaQuery

## Перед показом

Тимлид называет ревизию кода из отчёта регрессии. План третьей волны закреплён на `cb35f5023105cfa95633205712cee93ed4040080`. Для защиты используется проверенный сценарий на `examples/graph.fixture.json` с провайдером InMemory.

Из корня репозитория запустить приложение и проверить готовность хранилища.

```bash
docker compose up --build --detach --wait
curl --fail http://localhost:8080/health/ready
```

## Демонстрация

| Кто показывает | Действие | Ожидаемый результат |
| --- | --- | --- |
| Фронтенд | Открыть `http://localhost:8080/`, выбрать **Students Course** и выполнить запрос. | Колонки `id` и `name`, строки `s-1` Иванов и `s-4` Кузнецова. Выгрузить таблицу в JSON или CSV. |
| Бэкенд исполнения | Выполнить **Neighbors Course**, затем **Descendants Students** и **Aggregate Empty Course**. | Связь со студенческой дисциплиной, обход вложенности с сортировкой и одна строка агрегатов при пустой выборке. |
| Фронтенд | Выбрать **External Course**, выполнить запрос с `{"course":2}`, затем убрать параметр. | С параметром возвращаются две строки, без параметра видна диагностика `MQ307`. |
| QA | Выполнить **Unknown Variable** и нажать на сообщение об ошибке. | Видна диагностика `MQ300`, редактор выделяет `$c` в диапазоне `2:7–2:9`. |
| Бэкенд API | Открыть `http://localhost:8080/openapi/v1.json` и выполнить базовый запрос через REST. | OpenAPI описывает контракт. В ответе на базовый запрос видны таблица, тайминги и идентификатор запроса. |

```bash
curl --fail --include --header 'Content-Type: application/json' \
  --data '{"query":"for $s in elements(\"Student\") where $s.Course = 2 return { id: $s.Id }","parameters":{}}' \
  http://localhost:8080/api/v1/query
```

Для показа Metagraph использовать провайдер и операции, прошедшие приёмку по отчёту QA. При работе через стаб назвать его в начале показа.

## Запасной показ через CLI

Та же выборка выполняется из корня репозитория на том же fixture.

```bash
dotnet run --project src/MetaQuery.Cli -c Release -- run \
  --file examples/queries/students-course.mq --fixture examples/graph.fixture.json
dotnet run --project src/MetaQuery.Cli -c Release --no-build -- run \
  --file examples/queries/unknown-variable.mq --fixture examples/graph.fixture.json
```

Первая команда должна вернуть две строки и код выхода `0`. Вторая должна показать `MQ300` и завершиться с кодом `1`. После показа остановить Compose командой `docker compose down`.
