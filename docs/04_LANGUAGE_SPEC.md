# 4. Спецификация MetaQuery v0.1

## 4.1. Статус и принципы

По `mg_architect_v1.pdf` основа языка — XQuery 1.0 (пособие Самохвалова, Ревункова, Гапанюка, раздел 4.3). Эта спецификация описывает рабочий синтаксис v0.1 из второй волны. OpenAPI хранилища задаёт контракт провайдера, а конструкции MetaQuery определяются этой спецификацией. Когда команда согласует внешний синтаксис, совместимые формы путей можно отобразить на существующий `Source.Step` в лексере и парсере.

Для финальной волны действует рабочий синтаксис v0.1 по [плану `cb35f50`](07_PHASE_3_4_TASKS.md#4-стыковки-и-отсечки). Если ТЛ опубликует подтверждённую внешнюю грамматику, АР и БЭ1 сравнивают с ней источники `for`, шаги навигации, внешние переменные, приоритеты, `limit`/`offset` и позиции диагностик. В выпуск включаются согласованные изменения с пройденным сквозным прогоном.

## 4.2. Соответствие XQuery

- **Поддерживается:** `for`, `let`, `where`, `order by`, `return`, `declare variable $x external;`, комментарии `(: :)` (вложенные), арифметика `+ - * div mod`, сравнения `= != < <= > >=`, логика `and or not`, расширение `limit`/`offset`.
- **Отклоняется с `MQ202`:** несколько переменных в одном `for` через запятую, `at $pos`, `as xs:type`, диапазоны `1 to 5`, `eq/ne/lt/le/gt/ge`, XML-конструкторы, XPath-пути/`@attr`, `if/then/else`, `some/every`, `cast`/`instance of`/`typeswitch`, `group by`, Update Facility, пользовательские функции и модули, произвольный Cypher/SPARQL.
- **Отличия от XQuery:** повторное объявление переменной — ошибка `MQ301`; результат — таблица, а не последовательность XML-узлов.

## 4.3. Лексика

Язык чувствителен к регистру; ключевые слова — в нижнем регистре.

| Токен | Правило |
| :--- | :--- |
| Ключевые слова | `for let in where order by return elements neighbors children descendants out any declare variable external ascending descending true false null div mod and or not limit offset` |
| Переменная | `$` + идентификатор |
| Идентификатор | буква Unicode или `_`, далее буквы Unicode, цифры, `_` (кроме ключевых слов) |
| Строка | `"..."` или `'...'`; escapes: `\" \' \\ \n \t` |
| Целое / Десятичное | `[0-9]+` (`int64`) / `[0-9]+\.[0-9]+` (`decimal`) |
| Операторы / Разделители | `:= = != < <= > >= + - *` / `( ) { } , ; : .` |
| Комментарий | `(: ... :)`, допускает вложенность, эквивалентен пробелу |

Лексические ошибки: `MQ100` (незакрытая строка), `MQ101` (недопустимый символ), `MQ102` (незакрытый комментарий), `MQ103` (неверный числовой литерал или переполнение `int64`).

## 4.4. Грамматика (EBNF)

```ebnf
query          = prolog, flwor, [ limit-clause ], [ offset-clause ], EOF ;
prolog         = { "declare", "variable", variable, "external", ";" } ;
flwor          = for-clause, { clause }, [ where-clause ], [ order-clause ], return-clause ;
clause         = for-clause | let-clause ;
for-clause     = "for", variable, "in", source ;
let-clause     = "let", variable, ":=", expression ;
source         = "elements", "(", string-literal, ")"
               | "neighbors", "(", variable, ",", [ string-literal, "," ], direction, ")"
               | "children", "(", variable, [ ",", string-literal ], ")"
               | "descendants", "(", variable, [ ",", string-literal ], ")" ;
direction      = "out" | "in" | "any" ;
where-clause   = "where", expression ;
order-clause   = "order", "by", order-item, { ",", order-item } ;
order-item     = expression, [ "ascending" | "descending" ] ;
return-clause  = "return", projection ;
projection     = object | expression ;
limit-clause   = "limit", integer-literal ;
offset-clause  = "offset", integer-literal ;

expression     = or-expression ;
or-expression  = and-expression, { "or", and-expression } ;
and-expression = not-expression, { "and", not-expression } ;
not-expression = "not", not-expression | comparison ;
comparison     = additive, [ comparison-op, additive ] ;
comparison-op  = "=" | "!=" | "<" | "<=" | ">" | ">=" ;
additive       = multiplicative, { ( "+" | "-" ), multiplicative } ;
multiplicative = unary, { ( "*" | "div" | "mod" ), unary } ;
unary          = [ "-" ], postfix ;
postfix        = primary, { ".", identifier } ;
primary        = literal | variable | function-call | object | "(", expression, ")" ;
function-call  = identifier, "(", [ expression, { ",", expression } ], ")" ;
object         = "{", field, { ",", field }, [ "," ], "}" ;
field          = identifier, ":", expression ;
```

**Приоритеты (от слабого к сильному):** `or` → `and` → `not` → сравнения (не ассоциативны: `a = b = c` → `MQ200`) → `+ -` → `* div mod` → унарный `-` → `.` (доступ к свойству).

**Краевые случаи:**
- Пустой объект `{}` — синтаксическая ошибка `MQ200`.
- Повторяющиеся ключи в объекте (`{ a: 1, a: 2 }`) — семантическая ошибка `MQ309`.
- `offset` без `limit` разрешён (пропускает первые `N` строк).
- `limit` и `offset` принимают целые от `0` до `Int32.MaxValue`. Для диагностики парсер распознаёт отрицательное целое и передаёт его в семантику, если оно представимо как `int`. Десятичная запись или переполнение `int` дают `MQ308` при разборе. Отсутствующее значение и нечисловой токен остаются синтаксическими ошибками `MQ201` и `MQ200` соответственно.
- Возврат голой переменной элемента (`return $s`) без объекта запрещён (`MQ309`): в `return` допускается объект или скалярное/агрегатное выражение (тогда колонка называется `value`).

## 4.5. Источники навигации

| Источник | Возвращает |
| :--- | :--- |
| `elements("T")` | все элементы типа `T` (обязателен для первого `for`) |
| `neighbors($x, "R", out \| in \| any)` | соседи по связи `R` в указанном направлении |
| `neighbors($x, out \| in \| any)` | соседи по связям любого типа |
| `children($x)` / `children($x, "T")` | непосредственные дети (`ParentId = $x.Id`) |
| `descendants($x)` / `descendants($x, "T")` | все потомки до `MaxDescendantDepth` без повторов ID и без `$x` |

Аргумент-источник `$x` обязан быть переменной со значением элемента (`MQ304`).

Последующие `for` могут также использовать `elements("T")`. Для каждого входного кортежа такой оператор добавляет по одному кортежу на каждый элемент нового источника и сохраняет предыдущие привязки. Например, два независимых источника с двумя и тремя элементами дают шесть кортежей до фильтрации. Пустой источник даёт ноль кортежей. Лимит `MaxSourceRows` применяется к промежуточному потоку, превышение даёт `MQ403`.

Смысл `descendants` одинаков для провайдеров. При наличии доступных потомков за разрешённой глубиной запрос завершается с `MQ404`. Предел глубины одного HTTP-вызова хранилища относится к реализации адаптера, а `MaxDescendantDepth` — к запросу MetaQuery. См. [сопоставление порта с OpenAPI хранилища](02_ARCHITECTURE.md#сопоставление-порта-с-openapi-хранилища).

## 4.6. Типы, `null` и операции

Типы значений: `string`, `integer` (`int64`), `decimal`, `boolean`, `dateTime` (`DateTimeOffset`), `null`.

- **Свойства (`$x.Prop`):** `Id` и `Type` — встроенные строки; отсутствующее свойство → `null`; обращение к свойству у скаляра или цепочка `$x.A.B` (т.к. свойства скалярны) → `MQ400`.
- **Сравнения:** `int64` приводится к `decimal`. `null = null` → `true`; `null = 5` → `false`; `null != 5` → `true`; любое `< <= > >=` с `null` → `false`. Сравнение несовместимых типов или объектов/элементов → `MQ305` (статически) / `MQ400` (в рантайме).
- **Арифметика:** только числа; `Integer div Integer` → `decimal` (`5 div 2 = 2.5`); `null`, не-число или деление на 0 → `MQ401`.
- **Логика (`and`, `or`, `not`):** только `boolean`, иначе `MQ400`.
- **Сортировка (`order by`):** устойчивая; `null` считается наибольшим значением (последним при `ascending`, первым при `descending`).

## 4.7. Агрегаты и пустая выборка

- `count(expr)` считает кортежи, где `expr != null` (`count($s)` — все кортежи).
- `sum(expr)` работает только с числами (не-число → `MQ402`).
- `min(expr)` и `max(expr)` работают с числами, строками или датами одного типа (несовместимый тип → `MQ402`).
- Если в `return` есть агрегат, запрос агрегатный: смешивать агрегаты и неагрегированные поля кортежа нельзя (`MQ306`), `order by` в агрегатном запросе запрещён (`MQ309`).
- **На пустой выборке:** обычный запрос возвращает `0` строк; агрегатный — `1` строку (`count` → `0`, `sum` → `0`, `min`/`max` → `null`).

## 4.8. Функции

| Функция | Аргументы | Результат |
| :--- | :--- | :--- |
| `count(expr)` | любое (включая переменную элемента) | `integer` (агрегат) |
| `sum(expr)` | число | число (агрегат) |
| `min(expr)`, `max(expr)` | число, строка или `dateTime` | того же типа (агрегат) |
| `contains(str, sub)` | `string`, `string` | `boolean` (`false`, если `str` — `null`) |
| `dateTime(str)` | `string` (ISO 8601) | `dateTime` (неверный формат → `MQ400`) |

## 4.9. Статические проверки

| Код | Правило |
| :--- | :--- |
| `MQ300` | Переменная не объявлена |
| `MQ301` | Повторное объявление переменной |
| `MQ302` | Неизвестная функция |
| `MQ303` | Неверное число аргументов функции |
| `MQ304` | Неверный аргумент шага навигации (не элемент-переменная) |
| `MQ305` | Несовместимые типы литералов в сравнении/арифметике |
| `MQ306` | Смешение агрегатов и полей кортежа в `return` |
| `MQ307` | Значение объявленной внешней переменной отсутствует в `parameters` или передан ключ без объявления `external`. Явный `null` считается переданным значением. |
| `MQ308` | Числовой литерал для `limit`/`offset` отрицателен, записан в десятичной форме или выходит за пределы `int`. |
| `MQ309` | Дубликат ключа в объекте, `return $element` или `order by` в агрегате |

Внешняя переменная видна после объявления в прологе, остальные переменные входят в область видимости после обработки их `for` или `let`. `MQ307` для отсутствующего параметра указывает на объявление. У лишнего ключа из `parameters` позиция в тексте запроса отсутствует.

Прямая привязка `let $alias := $element` сохраняет вид переменной. Такой псевдоним подходит для `neighbors`, `children` и `descendants`. `return $alias` для элемента даёт `MQ309`, а навигация от псевдонима скаляра даёт `MQ304`.

Семантическая проверка применяет `MaxAstDepth` к вложенности выражений. Корень скалярного выражения имеет глубину 1, переход к дочернему выражению добавляет уровень. Для объектной проекции контейнер `return { ... }` занимает первый уровень, поля начинаются на втором. Значение ровно на пределе допустимо, более глубокий узел получает `MQ203`.

## 4.10. Таблица всех кодов диагностики

- **Лексика:** `MQ100` (незакрытая строка), `MQ101` (недопустимый символ), `MQ102` (незакрытый комментарий), `MQ103` (неверное число).
- **Синтаксис:** `MQ200` (неожиданный токен/структура), `MQ201` (неожиданный EOF), `MQ202` (не поддерживается в v0.1), `MQ203` (превышен размер/глубина AST).
- **Семантика:** `MQ300–MQ309` (см. 4.9).
- **Выполнение:** `MQ400` (тип в сравнении/логике/свойстве/дате), `MQ401` (тип или деление на 0 в арифметике), `MQ402` (неверный тип в агрегате), `MQ403` (превышен `MaxRows`/`MaxSourceRows`), `MQ404` (превышен `MaxDescendantDepth`), `MQ405` (таймаут), `MQ406` (отмена).
- **Хранилище:** `MQ500` (недоступно), `MQ501` (таймаут), `MQ502` (некорректный ответ), `MQ503` (ошибка провайдера).
- **Внутренняя:** `MQ900` (необработанная ошибка; в ответе только `correlationId`).

## 4.11. Эталонные примеры

1. **Выбор и проекция (`students-course.mq`):**
   ```text
   for $s in elements("Student")
   where $s.Course = 2
   return { id: $s.Id, name: $s.Name }
   ```
2. **Переход по связи:**
   ```text
   for $s in elements("Student")
   for $d in neighbors($s, "ENROLLED_IN", out)
   where $d.Code = "CS101"
   return { student: $s.Name, discipline: $d.Name }
   ```
3. **Вложенность и сортировка:**
   ```text
   for $dep in elements("Department")
   for $s in descendants($dep, "Student")
   order by $s.Name ascending
   return { department: $dep.Name, student: $s.Name }
   ```
4. **Внешняя переменная:**
   ```text
   declare variable $course external;
   for $s in elements("Student")
   where $s.Course = $course
   return { id: $s.Id, name: $s.Name }
   ```
5. **`let`, арифметика, логика:**
   ```text
   for $c in elements("Computer")
   let $mb := $c.Hdd * 1000
   where $c.Server = true and $mb >= 500000
   order by $mb descending
   return { name: $c.Name, storageMb: $mb }
   ```
6. **Вложенный объект:**
   ```text
   for $c in elements("Computer")
   for $p in neighbors($c, "USES_PROCESSOR", out)
   return { name: $c.Name, processor: { name: $p.Name }, specs: { op: $c.Op, hdd: $c.Hdd } }
   ```
7. **Агрегаты по заполненным оценкам**
   ```text
   for $dep in elements("Department")
   for $s in descendants($dep, "Student")
   where $s.Rating != null
   return { total: count($s), best: max($s.Rating), averageRating: sum($s.Rating) div count($s.Rating) }
   ```
8. **Подстрока:**
   ```text
   for $p in elements("Processor")
   where contains($p.Name, "Intel")
   return { name: $p.Name }
   ```

## 4.12. Демонстрационный набор данных (`examples/graph.fixture.json`)

- **Элементы:** `Department` (`Name`), `Student` (`Name`, `Course`, `Rating`, вложен в `Department`), `Discipline` (`Code`, `Name`), `Computer` (`Name`, `Op`, `Hdd`, `Server`), `Processor` (`Name`), `Upgrade` (`Date`, `Description`, вложен в `Computer`).
- **Связи:** `ENROLLED_IN` (`Student → Discipline`), `USES_PROCESSOR` (`Computer → Processor`).
- **Формат JSON:**
```json
{
  "elements": [
    {
      "id": "s-1", "type": "Student", "parentId": "dep-1",
      "properties": {
        "Name": { "type": "string", "value": "Иванов" },
        "Course": { "type": "integer", "value": 2 },
        "Rating": { "type": "decimal", "value": 4.5 }
      }
    }
  ],
  "relations": [
    { "id": "r-1", "type": "ENROLLED_IN", "from": "s-1", "to": "d-1", "properties": {} }
  ]
}
```
