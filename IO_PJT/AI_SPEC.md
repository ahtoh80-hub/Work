# AI_SPEC — рабочее ТЗ проекта IO_PJT для ИИ-разработчиков

**Назначение файла:** этот документ — входная точка для любой ИИ-системы (Cline, Copilot, Claude и т.п.), которой поручена доработка проекта IO_PJT. Он отвечает на вопросы «что за проект, где что лежит, как собирать, как добавлять новую функцию, каких правил придерживаться, какие есть ловушки» — чтобы ИИ не тратил время на повторное исследование и не нарушал сложившиеся конвенции.

**Как пользоваться:**
1. Прочитать этот файл целиком перед первой задачей.
2. Уточнить детали в файлах из §11 «Карта документации» (ТЗ.md — поведение, IOclass.md — модель данных и журнал фич, SCADA_XML_STRUCTURE.md — формат XML).
3. Перед правкой кода прочитать целевые файлы целиком (или их значимые фрагменты) — никогда не править «по памяти».
4. После изменения пройти §13 «Чек-лист новой фичи» и §14 «Приёмка».

**Актуальность:** версия программы **1.13** (`AppInfo.Version`), смоук **242 OK / 0 FAIL** (17 тестов), последний коммит ветки `main` — `ef2fdea` (F111–F117 — в рабочем дереве).

---

## 1. Обзор проекта

- **IO_PJT** (рабочее имя «IOListtoDB») — настольное Windows-приложение **WPF / .NET 8** (`net8.0-windows`, `<UseWPF>true</UseWPF>`, `Nullable=enable`, `ImplicitUsings=enable`).
- Назначение: импорт таблиц сигналов АСУ ТП (IO List) произвольной структуры из Excel в **Microsoft Access** (`.accdb` через ACE OLE DB), просмотр/редактирование/валидация, импорт карты адресации Modbus, связывание сигналов с картой (заполнение `M_*`-полей) и **генерация файлов для SCADA**:
  1. перечень «Тех.объекты» (`.xlsx`),
  2. **XML-блоки опроса Modbus** (`BufScadaPOUS`) — основной и самый сложный генератор,
  3. XML-экземпляры типовых алгоритмов (`BufScadaPOUS`).
- **Пакеты NuGet:** только `ClosedXML 0.104.1` (Excel) и `System.Data.OleDb 8.0.0` (Access). Новых зависимостей без явной необходимости не добавлять.
- **Язык интерфейса и журнала — русский.** Все сообщения пользователю, заголовки колонок, тултипы — по-русски. Код — идентификаторы на английском.
- Справочники (`Location`, `System`, `ExType`, типы I/O и т.д.) хранятся **строками; enum в модели данных не используется** (осознанное решение — хранение в Access TEXT).
- Исходники — UTF-8 (в большинстве файлов с BOM). Кириллица в строках, регулярках, путях — норма.

## 2. Быстрый старт (команды)

Все пути — из корня репозитория `Work\` (рабочая папка `c:\Users\RAN-Notebook\Desktop\Work`).

```powershell
# Сборка решения (ВАЖНО: .sln лежит в подпапке IO_PJT, не в корне!)
dotnet build "c:\Users\RAN-Notebook\Desktop\Work\IO_PJT\IO_PJT.sln" -c Debug
dotnet build "c:\Users\RAN-Notebook\Desktop\Work\IO_PJT\IO_PJT.sln" -c Release

# Смоук-тесты: СНАЧАЛА собрать решение, ПОТОМ запускать DLL напрямую
dotnet "c:\Users\RAN-Notebook\Desktop\Work\IO_PJT.Smoke\bin\Debug\net8.0-windows\IO_PJT.Smoke.dll"
# Код выхода 0 = все OK, 1 = есть FAIL. Итоговая строка: "ИТОГО: OK 120, FAIL 0".
```

**Ловушки запуска (обязательно к соблюдению):**
- **Не использовать `dotnet run` для смоука** — он пересобирает и может запустить устаревшую копию. Только `dotnet <путь-к-DLL>`.
- TFM смоука — тоже `net8.0-windows` (путь выше).
- Результаты сборки/тестов удобно писать в `%TEMP%`: `... > "$env:TEMP\build.log" 2>&1; Get-Content "$env:TEMP\build.log" -Tail 5`.
- При ошибках сборки — читать ПЕРВЫЕ строки лога (MSBuild пишет ошибки сверху).

## 3. Структура репозитория

```
Work\                                ← корень git-репозитория (origin: github.com/ahtoh80-hub/Work)
├── IO_PJT\                          ← основной WPF-проект
│   ├── IO_PJT.sln                   ← РЕШЕНИЕ (сюда добавлять проекты, напр. смоук)
│   ├── IO_PJT.csproj                ← net8.0-windows, WPF, 2 NuGet-пакета
│   ├── AppInfo.cs                   ← AppInfo.Version (сейчас "1.13")
│   ├── IOclass.md                   ← ГЛАВНЫЙ справочник: дерево IOPoint, DDL всех таблиц,
│   │                                   правила записи, ЖУРНАЛ фич (разделы F34…F117)
│   ├── SCADA_XML_STRUCTURE.md       ← полная расшифровка XML SCADA (BufScada/BufScadaPOUS)
│   ├── Генерация технологических объектов Modbus.md  ← спецификация колонок «Тех.объекты»
│   ├── Modbus RTU_TCP block.md      ← заметки по блокам Modbus RTU/TCP
│   ├── IOLISTtoDB_v0.MD             ← архивная история ТЗ (v0)
│   ├── _Specification\              ← исходные задания/скриншоты/примеры (read-only)
│   ├── Data\
│   │   ├── Schema.cs                ← ИМЕНА ВСЕХ ТАБЛИЦ БД (константы + DDL-шаблоны)
│   │   ├── FieldRegistry.cs         ← реестр колонок IO_LIST (алиасы, типы, обязательность)
│   │   └── FieldDescriptions.cs     ← описания полей для UI
│   ├── Models\
│   │   ├── IoPoint.cs               ← дерево IOPoint (IOclass) + M_-группа Modbus + Typno
│   │   ├── ModbusBlockPlan.cs       ← планы блоков + ScadaMbGenSettings (настройки F13)
│   │   ├── ModbusMapEntry.cs        ← строка карты MODBUS_MAP
│   │   ├── ModbusLinkRule.cs        ← правило связывания (маски)
│   │   ├── AlgoGenPlan.cs           ← планы генерации типовых алгоритмов (F65)
│   │   └── … (ColumnMapping, AuditRecord, ValidationReport, UpsertResult, ExcelRowData…)
│   ├── Services\                    ← ВЕСЬ БИЗНЕС-КОД (см. §4; SchemaDescriptions — F117)
│   ├── ViewModels\                  ← MVVM: ViewModelBase, RelayCommand, VM всех окон
│   ├── Views\                       ← XAML окон (+ code-behind)
│   └── Resources\Styles.xaml        ← общие стили
├── IO_PJT.Smoke\                    ← смоук-тесты (консольный проект, ссылка на IO_PJT)
│   ├── IO_PJT.Smoke.csproj
│   ├── Program.cs                   ← partial-класс: Main, Check/Log/RunTest, помощники БД
│   ├── Tests.Db.cs                  ← тесты 1–2 (схема, upsert)
│   ├── Test3.MapImport.cs           ← тест 3 (импорт карты)
│   ├── Test4.Masks.cs               ← тест 4 (маски)
│   ├── Test5.Link.cs                ← тест 5 (связывание)
│   ├── Test6.Plan.cs                ← тест 6 (план блоков)
│   ├── Test7.Xml.cs                 ← тест 7 (генерация XML)
│   ├── Test8.MasterObjects.cs       ← тест 8 (объекты мастер-шаблона F101)
│   ├── Test9.RealTemplate.cs        ← тест 9 (реальный шаблон ModbusTCP_reserv_v0.xml)
│   ├── Test10.MasterObjectsBug.cs   ← тест 10 (баг ..._MAIN.BUSY.Busy)
│   ├── Test10.1_MasterObjectsBugSimple.cs ← тест 10.1 (юнит-проверки маппинга)
│   ├── Test11.UnboundBits.cs        ← тест 11 (F105 удаление непривязанных битов)
│   └── Gen.Common.cs                ← общие генераторы данных для тестов (xlsx через ClosedXML)
└── Work\                            ← рабочие данные пользователя (НЕ код)
    ├── ТЗ.md                        ← утверждённое ТЗ (ревизии, только реализованное)
    ├── _Шаблоны\*.xml               ← примеры XML-шаблонов SCADA
    └── … (Excel/Access файлы проекта)
```

## 4. Архитектура

### 4.1 Слои

```
Views (XAML + code-behind)          ← только визуал; code-behind минимальный (конструктор, DataContext)
   ↓ Binding / ICommand
ViewModels (ViewModelBase + RelayCommand)  ← состояние окна, команды, валидация UI, вызовы сервисов
   ↓ прямые вызовы (без DI-контейнера)
Services (sealed-классы)            ← ВЕСЬ бизнес-логика, работа с OleDb/Excel/XML
   ↓
Data (Schema, FieldRegistry) + Models (IoPoint и др.)
```

- DI-контейнера НЕТ: сервисы создаются вручную. Агрегат — **`AppServices`** (`Services/AppServices.cs`): один объект на главное окно, содержит `Log` (EventLogger), `Creator` (TableCreator), `Audit`, `Mapping`, `Repo` (IOListRepository), `Import`, `ModbusMaps`, `ModbusLink`, `ModbusLinkRules`, `ScadaTechObjects`, `ModbusBlocks` (ModbusBlockPlannerService), `ModbusBlocksXml` (ScadaTemplateXmlService), `AlgoTemplates`, `AlgoXml`. Переключение БД/таблицы — `UseDatabase(path)` / `UseTable(name)` (пересоздаёт сервисы + `ServiceSchema.EnsureServiceTables`).
- Окна SCADA (F13/F65/F12) создают **свои** экземпляры сервисов от текущего `DbPath`, не проходя через `AppServices`.

### 4.2 MVVM-конвенции

- Базовый класс — **`ViewModelBase`** (`ViewModels/RelayCommand.cs`): `Raise(name)` и `Set<T>(ref field, value, name)` (возвращает false, если значение не изменилось).
- Команды — **`RelayCommand`** / **`RelayCommand<T>`** (делегат + предикат, `CommandManager.RequerySuggested`).
- Свойства VM — стандартный INPC-паттерн через `Set(ref _x, value, nameof(X))`.
- Привязки в XAML — `Mode=TwoWay` для редактируемых, `OneWayToSource` для обратной записи. Свойства модели настроек должны быть INPC (иначе чекбокс не отработает).

### 4.3 Сервисы (карта ответственности)

| Сервис | Файл | Роль |
|---|---|---|
| `TableCreator` | TableCreator.cs | DDL: создание БД/таблиц/колонок, `EnsureServiceTables`, `EnsureColumns` (ALTER ADD) |
| `ServiceSchema` | ServiceSchema.cs | идемпотентная гарантия служебных таблиц на сессию (кэш по пути БД) |
| `SchemaDescriptions` | SchemaDescriptions.cs | F117: описания таблиц/полей Access через DAO (create/open, отдельный STA-поток) |
| `FieldRegistry` | FieldRegistry.cs | реестр колонок IO_LIST: типы, алиасы, обязательность |
| `IOListRepository` | IOListRepository.cs | CRUD IO_LIST, upsert по Tag+System+Plant, выборки |
| `ImportService` | ImportService.cs | конвейер импорта Excel → IO_LIST (нормализация, аудит, транзакция) |
| `ExcelReader` / `ExcelExportService` | *.cs | чтение/запись `.xlsx` (ClosedXML); F146/F146.1: `ExportAuditByFields` — сводка строками «поле — N» (каждая строка — гиперссылка на вкладку поля) + «Итого — N», вкладка на каждое поле (`Models/AuditFieldExport.cs`) |
| `Validator` | Validator.cs | E001–E009 / W001–W008 |
| `AuditService` / `EventLogger` | *.cs | `IO_LIST_Audit` и журнал событий (лимит 5000); F147.1: генерируемые поля (`Schema.AutoColumns` — `PTag_*`, `REV_FileName/Sheet/RowNumber/Author/DateEntered/DateModified`) в историю не пишутся — только `Tag` и поля данных из «Полей аудита» (F141) |
| `MappingService` | MappingService.cs | шаблоны маппинга (`MappingTemplates`) |
| `ModbusMapService` | ModbusMapService.cs | импорт/хранение `MODBUS_MAP` («Сравнение»/«Заменить») |
| `ModbusLinkService` | ModbusLinkService.cs | связывание IO_LIST ↔ MODBUS_MAP (эвристики ролей) |
| `ModbusLinkRuleService` | ModbusLinkRuleService.cs | ручные маски `MODBUS_LINK_RULES` |
| `MaskPattern` | MaskPattern.cs | компиляция масок `{Кол}`, `*`, `?`, `(±N)`, Score/FindBest |
| `ScadaTechObjectService` | ScadaTechObjectService.cs | F12: генерация `.xlsx` «Тех.объекты» + `SCADA_TYPE_MAP` |
| `ScadaTechObjectReader` | ScadaTechObjectReader.cs | F142/F148: чтение перечня `.xls` (97-2003) и `.xlsx` обратно в строки; лист — по имени `TEHOBJ`/алиасу, иначе по распознанной шапке F12 (предупреждение); `Format`/`SheetPickedByHeader` |
| `SheetGridFactory` / `ISheetGrid` | SheetGrid.cs | F148: книга Excel без Excel/Office — формат по сигнатуре (OLE2 → NPOI/HSSF, ZIP → ClosedXML), лист сеткой текстовых значений (числа/даты/формулы) |
| **`ModbusBlockPlannerService`** | ModbusBlockPlannerService.cs | F13: **план блоков** (группировка, пакеты, резерв), настройки `SCADA_MB_SETTINGS`, правила SlaveId/Typno |
| **`ScadaTemplateXmlService`** | ScadaTemplateXmlService.cs | F13: **генерация XML** мастер-блоков из шаблона, маппинг объектов, токены |
| **`ScadaDataOutXmlService`** | ScadaDataOutXmlService.cs | F13: **data-цепочки** (Data_Out/Data_In), биты, F75/F12/F97/F105 |
| `ScadaAlgoService` / `ScadaAlgoXmlService` | *.cs | F65: типовые алгоритмы (TYPNO, привязки, пагинация файлов) |
| `ScadaLibraryService` | ScadaLibraryService.cs | F142: разбор библиотеки типов SCADA (типы/шаблоны/примитивы/связи), `BuildPouXml` для предпросмотра; F144: `BuildOnePouElement`/`BuildPousDocument` (подстановка имён/`IV`, несколько POU в файле) |
| `ScadaPouObjectService` | ScadaPouObjectService.cs | F144: именованные объекты шаблонов библиотеки, правила `{var}`/авто-префикса, шаблон по полю «Шаблон», генерация POU с раскладкой по контроллерам и шаблонам, привязки `pouobj`, TYPNO → шаблон (`SCADA_POU_TYPNO_MAP`) |
| `ScadaCardAuditService` | ScadaCardAuditService.cs | F143: аудит привязки карточек (`ISACARDSINFO` ⇄ `Block/Params/@cardId`): чужая карточка, карточка без `rec`, дубли `rec`, неиспользуемые карточки (`CardAuditReport`) |
| `DbProbe` | DbProbe.cs | пробное соединение с лимитом 5 с, распознавание блокировок |
| `TagParser` / `ValueConverter` | *.cs | парсинг тегов, конвертация шкал |
| `ReportBuilder` / `TableCreator` | — | отчёты истории, резервные копии |

### 4.4 Типовой поток любой SCADA-задачи

```
Пользователь → Окно (Views/*.xaml) → VM (ViewModels/*)
   → LoadSettings() / LoadXxx()  (читает Name/Value-таблицу настроек)
   → [кнопка] Build/Generate    (VM собирает входные данные из БД)
   → Service.BuildPlan(...)     (ModbusBlockPlannerService — план в памяти)
   → Service.GenerateXml(...)   (ScadaTemplateXmlService / ScadaDataOutXmlService — XML в файл)
   → предупреждения/ошибки → панель окна + EventLogger
   → SaveSettings()             (обратная запись Name/Value)
```

## 5. Модель данных и база Access

### 5.1 IOPoint / IO_LIST

- Дерево `IOPoint` (Models/IoPoint.cs) описано **полностью** в `IOclass.md` (разделы «Полная иерархическая структура», «Детальное описание всех классов»): группы `Identification` (Tag, System, Plant, Loop, Logic, IoType, Location, Controller…), `Signal` (Service, SignalType, ExType…), `Ranges` (Primary/Secondary/Alarms — TEXT), `Modbus` (M_-поля: `M_PlcTag`, `M_SlaveIdMain`, `M_Address`, `M_Bit`, `M_DataType`, `M_FuncCode`, `M_Timeout`, `M_BusBlockRes`, `M_BusDataOutRes`, `M_Bit_Offset`…), `Cable`, `Equipment`, `Revision`, `Typno`.
- **F124:** в `IO_LIST` добавлена колонка `M_Typno` (Schema.DataColumns, авто-ALTER; старым базам копируется из `Typno`). Генерация Modbus (`BuildPlan`, `SCADA_TYPNO_MAP`, «Заполнить из данных») использует `M_Typno`; `Typno` оставлен для логики.
- **F125:** мастер-шаблоны пакетов — «Из файла…» сразу в `SCADA_MASTER_TEMPLATES` (без редактора); списки TCP/RTU убраны, генерация берёт первый шаблон протокола (`ApplyDefaultMasterTemplateNames`), правила Typno/станции приоритетнее.
- **F126:** при пустом превью статус перечисляет незаполненные обязательные поля Modbus с числом точек (`MissingModbusFields`: M_PlcTag, M_Typno, M_FuncCode, M_Address, M_SlaveIdMain/IP) и пишет предупреждение в журнал.
- **F127:** копирование настроек объектов data-шаблонов — правая кнопка на объекте/шаблоне: «Копировать/Вставить свойство объекта», «Копировать/Вставить свойства шаблона» (только совпадающие имена); бит — только при «Адрес/бит», у Tagname режим/бит пропускаются.
- **F127.1:** `MbDataTemplateVarRow.IoColumn/Literal` — INPC; после вставки свойств грид обновляется сразу (`DataTemplateVarsView.Refresh`).
- **F128:** `TemplatePouPreviewWindow` (только чтение) — контекстное меню «Предпросмотр POU…» на «Data-шаблоны»/«Мастер-шаблоны пакетов»; разбор XML в `Services/TemplatePouLayoutService.cs` (`TemplatePouLayout.BuildPages`), тело data-шаблона — `ScadaModbusBlocksViewModel.TemplateBodyOf`.
- **F129:** `Services/XmlTextGuard.cs` — декодирование файла (BOM/UTF-8 + побайтовый fallback Windows-1251 для смешанных кодировок), поиск символов вне `Char` XML 1.0 (`0x00–0x08`, `0x0B`, `0x0C`, `0x0E–0x1F`, `0xFFFE/0xFFFF`, одиночные суррогаты, ссылки `&#8;`) с кодом/строкой/позицией/атрибутом/примером, замена на текстовые escape (`0x08 → \b`), `TryParse`/`EnsureSavable`. Импорт (data-шаблон, DataIn, мастер, логика, «Из файла…») → `TemplateXmlIssueWindow` («Отменить импорт» / «Заменить на \b и продолжить», копирование/сохранение отчёта, см. `Views/TemplateXmlUi.cs`); тела с ошибками в БД **не пишутся** (`TemplateXmlException` в `SaveDataOutTemplate`/`SaveDataInTemplate`/`SaveMasterTemplate`/`SaveInlineTemplate`/`SaveLogic`/`SaveDataTemplate`). `ParseTemplateObjects` обходит блоки `31/34` напрямую (несколько цепочек в одном `OnePOU`) и имеет `out string error`; `Parse`/`ParseTextObjects`/`BuildPages` возвращают предупреждения (`DataOutTemplateInfo.Warnings`, `PouPreviewDocument.Warning`) — ошибки не «глотаются».
- **F130:** `Views/GridColumnStretch.cs` — attach-свойство `Proportional` (attach к `DataGrid`): на первой раскладке все колонки переводятся в `DataGridLengthUnitType.Star` с весом = `ActualWidth` (текущая ширина), `MinWidth` = 65 % исходной; далее растяжение/сжатие всех колонок пропорционально при любом ресайзе, ручная правка ширины сохраняется. Включено общим стилем `DataGrid` в `Resources/Styles.xaml` (действует на все таблицы приложения); `GridColumnStretch.ApplyNow(grid)` — ручной/тестовый вызов.
- **F131:** в окне генерации блоков Modbus (`ScadaModbusBlocksWindow`) группа привязок переименована в «Таблица data привязок из IO List», под таблицей — внешний ползунок `BindingsHSlider` (`Views/GridScrollSync`, синхронизация с внутренним `ScrollViewer` `BindingsGrid`). Для этой широкой таблицы F130 отключено (`ui:GridColumnStretch.Proportional="False"`), «Тег IO_LIST» — 220 px: прокрутка вместо сжатия колонок. Исправлены тексты «ЗЗЗаписать»/«ЗЗаписать» → «Записать привязки в IO_LIST», «параллленно» → «параллельно», «иИмя» → «имя».
- **F132:** юнит мастера шаблона = **логика пакета Modbus** — компонента связности блоков с 1 мастером (обычный пакет) либо с 2 (main + RESERVE одного пакета: резервированное соединение к тем же данным). `ScadaTemplateXmlService.AnalyzeUnits(grafTpl, root)` (public, `TemplateUnits`/`TemplateUnit`: `MasterT11`, `MasterInfo`, `BlockT11`, `IsPair`, `Components`, `AmbiguousGroups`) — общий анализ для `Parse` и `Write`: 1–2 мастера → юнит, 3+ → непригодная компонента (предупреждение), без мастеров → общая логика. `Write` клонирует весь юнит один раз на main-пакет; RESERVE получает имя `ReserveTwin.MasterName` (F68) или `{имя main}_reserve`, IV/cardId — из twin-плана (`BuildMasterIv(srcIvR, p.ReserveTwin ?? p, …)`), входы — из связей юнита (`side = twin`), twin-пакеты не кластеруются (`IsReserve && hasReserveSide`), `masterMeta` содержит обе стороны. `TemplateInfo`: `UnitCount`, `ReserveInUnit`, `Splittable`, расширенная `Summary`; непригодный шаблон → понятная ошибка `Parse`. `MasterTemplateByTypno` (F123) отбрасывает непригодный шаблон с предупреждением (fallback станция/протокол). Устойчивость: `WriteProtocolSplit` изолирует группу (`try/catch` → предупреждение + пропуск), split-экспорт — пару (файл блоков) и data-файл одного Typno; в статусе — счётчик предупреждений.
- **F133:** в таблице «Станции slave» (`SCADA_MB_SLAVE_RULES`) мастер-шаблон больше не задаётся — он выбирается по Typno (`SCADA_TYPNO_MAP.MasterTemplate` над `M_Typno`, F123), иначе по протоколу станции (F125); колонка «Мастер шаблона» убрана (в БД остаётся для совместимости, на генерацию не влияет — предупреждение при экспорте). Новая колонка-признак **`Reserve`** («Резерв. master», YESNO; миграция `TableCreator.EnsureServiceTables` добавляет колонку и заполняет `True` у существующих станций, NULL → `true`): `false` — пара main + RESERVE не создаётся (нет reserve-пакетов/блоков даже при заполненном резервном IP, предупреждение F133 в `BuildPlan.AddReserveTwin`), `true` — прежняя логика F68. Модель — `MbSlaveIdRule.Reserve`. У «Таблицы data привязок из IO List» удалён внешний ползунок F131 (`BindingsHSlider`, `Views/GridScrollSync`) — прокрутка штатной полосой таблицы (`HorizontalScrollBarVisibility="Auto"`).
- **F134:** в окне «Генерация блоков Modbus» **нет инлайн-редакторов XML** — тела шаблонов живут только в БД, правка — только в окне «Код» (`TemplateCodeWindow`, там же кнопка «Проверить» с валидатором `ValidateMasterTemplateText`/`ValidateDataTemplateText`). Активный шаблон выбирается в перечнях: `MakePrimaryMasterCommand` (`MakePrimaryMaster` — шаблон назначается своему протоколу TCP/RTU, `SaveSettings` сразу), `MakePrimaryDataTemplateCommand` (`MakePrimaryDataTemplate` — только чтение/логика, `CanMakePrimaryData` отсекает шаблон записи). `CheckSelectedMasterTemplateCommand`/`CheckSelectedDataTemplateCommand` («Проверить») разбирают выбранную строку и **не** меняют активный шаблон. Подписи `ActiveMasterTemplatesText`/`ActiveDataTemplateText` показывают активные шаблоны и контекст F119.3. Легаси-строки `SCADA_MB_TEMPLATE` («current»/«dataout») один раз переносятся в именованные шаблоны (`MigrateLegacyInlineTemplates` → `Из_редактора_<дата>`, дедупликация по телу, очистка строки; при ошибке — резервный источник `_legacy*Fallback`). `InvalidateTemplateCache()` сбрасывает разобранные тела после сохранения кода/смены основного/перечитывания перечней; `Build`/`Export`/`ExportSplit` всегда вызывают `CheckMasterTemplate`/`CheckDataTemplate`, `DataTemplateContext` резолвит основной шаблон из БД (поля `InlineTemplateText`, `InlineDataOutText`, `_dataOutTemplateText`, `SelectedDataOutTemplate`, `SelectedDataInTemplate` удалены). Доводка F134: результат «Проверить» — в отдельных подписях `MasterCheckText`/`DataCheckText` (`TemplateStatus`/`DataOutTemplateStatus` остаются статусом активного шаблона), сообщение о переносе легаси — в `TemplateMigrationNote` (дописывается к строке состояния конструктора), миграция не переключает уже выбранный основной TCP-шаблон (флаг `hadPrimary` считается до `LoadMasterTemplateList`, т.к. F125 подставляет первый шаблон протокола), `DeleteMasterTemplate` после удаления активного пересчитывает выбор, сохраняет его в `SCADA_MB_SETTINGS` и вызывает `CheckMasterTemplate`, а `OnSettingsPropertyChanged` (подписка на `Settings.PropertyChanged` в конструкторе) обновляет подписи и сбрасывает разобранное тело при ручном вводе имён шаблонов.
- **F135:** механизм «основного data-шаблона» удалён — шаблон привязок задаётся **только** правилом «Typno → шаблон привязок» (`SCADA_TYPNO_MAP`). Из окна убраны группа «Основной data-шаблон», кнопка «Сделать основным» у data-шаблонов, подписи `ActiveDataTemplateText`/`DataOutTemplateStatus`; настройка `DataOutTemplateName` удалена из `ScadaMbGenSettings`/`SettingKeys` (в `ObsoleteSettingKeys`); удалены `MakePrimaryDataTemplate`, `CanMakePrimaryData`, `CheckDataTemplate`, `LoadDataOutTemplateText`, `TryLoadDataOutTemplateFromDb`, `DataTemplateContext`, `PickDataTemplateContext`. Генерация вызывает `ScadaDataOutXmlService.WriteMulti` с `allowDefaultTemplate: false` (техническая основа — `FirstRuleTemplateText`, только для структуры/счётчиков): правило без шаблона → предупреждение `F135` и привязка без цепочки (простая), Typno без правила → предупреждение `F33`, без правил с шаблоном вовсе — исторический простой файл привязок. Маппинг объектов (`CurrentDataTemplateKey`) — по выбранной строке перечня «Data-шаблоны». UI: таблица «Станции slave» перенесена во вкладку «① Шаблоны пакетов (Master)» выше «Пакетирования». Версия 1.43, смоук 465 проверок.
- **F136:** окно «Предпросмотр POU» (`TemplatePouPreviewWindow`) показывает **имена входов/выходов** функциональных блоков и рисует текстовые комментарии с настройками из шаблона.
 Разбор (`Services/TemplatePouLayoutService.cs`): имя пина — 3-е поле `FirstPoint FP` (выход блока-источника) / `LastPoint LP` (вход блока-приёмника), координата подписи — якорь связи `PointList/PL` (первая точка для выхода, последняя для входа; нет точек — середина ребра блока, `OutAnchor`/`InAnchor`); `PouPreviewBlock` получил `Inputs`/`Outputs` (`PouPreviewPort: Name, X, Y, IsNumeric`), `Ci`/`Co` из `Params`, `IsFunctional` (GROBJTYPE 35/36/37); `PouPreviewLink` — `FromPort`/`ToPort`. `TemplatePouLayout.BuildPorts` собирает пины после `ReadLinks`: **числовые** имена ISaGRAF («0», «1») скрываются и только считаются (`PouPreviewPage.NumericPortCount`, в статусе «портов: N (числовых скрыто: M)»), повторные связи одного пина подпись не дублируют, списки сортируются по Y. Текст: `Services/PouPreviewTextStyle.cs` (`PouTextStyle`, `PouPreviewTextStyle.Parse`) — в `PouPreviewPrim.Text` попадает **только** `[TEXT]` (многострочный — до следующего ключа), а `[USERFONT]=размер;гарнитура;флаги;цвет;` (пункты → px ×96/72, флаг 1 — bold, флаг 2 — italic, COLORREF `0x00BBGGRR` → `#AARRGGBB` через `ColorRefToHex`), `[LINEHEIGHT]` и `[HINT]` применяются при отрисовке (`AddPrim`: `FontFamily`, `FontSize`, `FontWeight`, `FontStyle`, `Foreground`, `LineHeight`/`LineStackingStrategy`), `[FONTID]`/`[DELTAST]` остаются в модели и подсказке (`[DELTAST]` в WPF не применяется — межсимвольный интервал не настраивается). `ComputeBounds` учитывает ширину подписей пинов (`PortLabelWidth`, `PortLabelFontSize = 8`, `PortLabelGap = 3`, `PortLabelHeight = 12`) и реальную ширину/высоту текста, поэтому крайние подписи не обрезаются. UI: чекбокс «Порты» (`PortsCheck`, включён по умолчанию), подсказка блока перечисляет пины и `CI`/`CO` (`TooltipFor`/`PortNames`). Версия 1.44, смоук 510 проверок (тест 34, включая реальные шаблоны `Work\_Шаблоны`). Подписи пинов стоят **над линией связи** (низ текста на `PortLabelLineGap = 2px` выше пина), иначе линия перечёркивала середину имени входа/выхода; та же геометрия учтена в `ComputeBounds`.
- **F137:** предпросмотр **сгенерированного** кода по строке превью: контекстное меню «Предпросмотр POU…» у таблицы пакетов («мастер-блок пакета», «data-цепочки пакета», «мастер-блок + data») и у таблицы data-привязок («цепочка сигнала», «мастер-блок пакета»); правая кнопка выделяет строку.
 XML пересчитывается на каждый клик **тем же конвейером, что экспорт**: `ScadaTemplateXmlService.WriteProtocolSplit` (мастер-блок), `ScadaDataOutXmlService.WriteMulti` с `allowDefaultTemplate: false` (data-цепочки, F135), «мастер + data» — публичный `GeneratedXml Merge(first, second)` (обёртка над `MergeSplitResults`; возвращает **склеенный** документ). В БД/файлы ничего не пишется, снимок не хранится: все входы (шаблоны, правила Typno, маппинги `SCADA_TEMPLATE_VARS`, настройки, строка плана) уже в БД. Область — `Services/MbPreviewScope.cs`: `MainPacketOf` (F68: reserve → main-twin, иначе `WriteMulti` пакет отбросит), `ScopeToBinding` (копия пакета ровно с одной привязкой; сохраняются `MasterName/No/Station/Controller/Ip*/Port/SlaveId/FuncCode/Address/Count/TimeoutMs/Protocol/BitOffset/ReserveTwin/ColumnValues`, исходный пакет не меняется), `TitleForPacket/TitleForBinding`, `SummaryForPacket/SummaryForBinding`. Точка входа — `ScadaModbusBlocksViewModel.BuildPreview(MbPreviewKind kind, MbPacketPlan? packet, MbBinding? binding = null)` → `Models/MbPreviewResult.cs` (`Kind/Title/Xml/Summary/Error/Warnings`, `Ok`, `Fail`, `KindLabel`); отказы (нет плана/мастер-шаблона/строки, исключение) — сообщением, не исключением; в сводку добавляется «ID условные (Base T11/card)». `TemplatePouPreviewWindow` — перегрузка `(title, body, summary, warnings)`: `SummaryPanel` («что показано») и `WarningsPanel` (красный блок `F33/F84/F135/…`); конструктор F128 `(имя, тело)` сохранён. Версия 1.45, смоук 553 проверки (тест 35).
- **F138:** сигналы, удаляемые импортом, **переносятся** в новую таблицу `IO_LIST_DEL` — полная копия структуры `IO_LIST` (все колонки + `ID`), без уникального индекса `Tag` (история переносов), чтобы старые данные сохранялись после импорта. `Schema.DeletedTable`, `TableCreator.EnsureDeletedTable()` (идемпотентно; гарантия также в `EnsureServiceTables` и перед импортом в `ImportViewModel`), для старых баз — `EnsureColumns`. Перенос (а не копия): `IOListRepository.MoveAllToDeleted()` / `MoveIdsToDeleted(ids)` — `INSERT INTO [IO_LIST_DEL] (<все колонки + ID>) SELECT … FROM [<таблица>]` + `DELETE` в одной транзакции (в сессии импорта — в её транзакции; значения всех полей и `ID` сохраняются). Источники: (1) теги, помеченные к удалению при замене документов (F2.11) — `MarkMissingTagsForDeletion` пишет причину в `REV_Description`, аудит `MarkedDelete`, затем переносит строку (строки, помеченные старой версией, тоже переносятся при следующей замене); (2) режим «Заменить» (F2.7) — `ImportService` вызывает `MoveAllToDeleted` вместо `Clear()` (ручная кнопка «Очистить таблицу» главного окна по-прежнему `Clear()`). Отчёт: `ImportReport.MovedToDeleted`, «перенесено в IO_LIST_DEL: N»; UI: режим «Заменить (старое → IO_LIST_DEL)», подтверждение перед импортом, обновлены `ReplaceDocumentDialog`/`HelpWindow`; аудит массового переноса — одна запись `Delete` с `NewValue = IO_LIST_DEL`. Версия 1.46, смоук 592 проверки (тест 36).
- **F139 (1.47):** идентичность документа «файл + вкладка» — `Services/DocumentRef.cs` (`File`/`Sheet` — `Trim`, включая NBSP; `Key`/`Same` — без учёта регистра; внутренние пробелы значимы). Причина фикса: в рабочей БД `REV_Sheet = " SIS-EN"`, прежний SQL `[REV_Sheet] = 'SIS-EN'` давал 0 строк → отсутствующие теги не переносились («тихий ноль»). `GetDocuments` нормализует и дедуплицирует документы; `MarkMissingTagsForDeletion` отбирает строки **в памяти** и возвращает `ReplaceDocumentResult` (`Tags`/`Moved`/`Scanned`/`Relined`); `ImportService` — `W009_ReplaceDocumentNotFound` при `Scanned = 0`, журнал «сверено/перелиновано», `ImportReport.ReplaceScanned`/`Relined`, `IsSameDocument`/`IsReplacedDocument` через `DocumentRef` (нет ложных `Duplicate`). Смоук — тест 37.
- **F140 (1.47):** архив `IO_LIST_DEL` доступен из UI: `DeletedArchiveWindow` + `DeletedArchiveViewModel` (меню «Таблица» и кнопка тулбара «🗄 Архив IO_LIST_DEL»), фильтры Tag/файл/вкладка/система/период, мультивыбор, «Восстановить выбранные»/«Восстановить все по фильтру», «Выгрузить в Excel» (`ExcelExportService.ExportDeleted`). Служебные колонки архива: `SRC_ID` (`LONG` — исходный ID), `SRC_Table` (`TEXT(64)` — таблица-источник), `ID` — собственный `COUNTER` (строки разных таблиц с одинаковыми ID не конфликтуют); миграция F138-архива — `EnsureDeletedTable`/`EnsureServiceTables`. Репозиторий: `GetDeleted(DeletedFilter)`, `CountDeleted(...)`, `RestoreIdsFromDeleted(ids)` — обратный перенос (INSERT + DELETE в одной транзакции, исходный ID при свободности, иначе новый — `RestoreResult.IdRegenerated`); чужой `SRC_Table` и существующий тег — пропуск с причиной (`RestoreResult.DetailsText`). Аудит — `AuditAction.Restore` («восстановлен из IO_LIST_DEL», синим), колонка `Restore` в отчёте F7.8. Смоук — тест 38, итог 689 проверок.
- **F142 (1.49):** «SCADA → Генерация технологических объектов на POU…» — окно `Views/ScadaPouGenerationWindow.xaml(.cs)` + `ViewModels/ScadaPouGenerationViewModel.cs` открывает **библиотеку типов SCADA** (`.xml`, `SCADATA_VER VER="29"`) и **перечень тех.объектов** (`.xlsx`, лист `TEHOBJ`) и показывает структуру схемы; БД не меняется. Разбор: `Services/ScadaLibraryService.cs` — потоковый (`XmlReader` + `ReadSubtree` по `/root/SECTION/OTHER/OBJTYPE`; группа = наличие `CHILD/OBJTYPE`, иначе плоский тип), файл 44 МБ не держится в памяти. `TEMPLATES/TEMPLATE/CONTENTS` — **структурный XML** (`<grprim>`: `ID`, `GROBJTYPE`, `PAGEID`, `X/Y/WIDTH/HEIGHT`, `MSORT`, `PARAMS`, `CARDID`, `OBJMSID`, `FIELDSID`, `TYPENAME`, `LIBNAME`, `IV`), а `PARAMS` — набор ключей `[TEXT]/[CI]/[CO]/[Order]/[COMMENT]/[VMODE]/[FP]/[LP]/[PL]/[HINT]/[FONTID]/[USERFONT]/[DELTAST]/[LINEHEIGHT]` (`Models/ScadaSchemeParams`, многострочный `[TEXT]`, поиск без учёта регистра). Виды примитивов: 1 подпись, 2 рамка, 7 линия, **20/21 соединение**, 31 канал (`CARDID`→`ISAOBJ`), 34 константа, 35 операция, 36 функция, 37 вызов ФБ (`TYPENAME`+`LIBNAME`). Соединение: `[FP]`/`[LP]` = «ID|флаг|порт|a,b,c,d», `[PL]` — ломаная (маркеры «*» считаются отдельно); статусы концов `ScadaEdgeStatus` = `resolved`/`empty`/`zero`/`missing`, «неразрешённое соединение» — любой конец не `resolved` (`AttachEdges`). Модели — `Models/ScadaLibrary.cs` (`ScadaLibraryCatalog`/`Group`/`Type`/`Isa`/`Channel`/`Template`/`ScadaSchemePrimitive`/`ScadaSchemeEdge`/`ScadaSchemeEnd`; `Channel.PGroupId < 0` → ISAOBJ, `> 0` → PARAM). Схема рисуется **существующим** окном предпросмотра POU (F128/F136): `ScadaLibraryService.BuildPouXml` собирает `BufScadaPOUS` (блоки `T11ID/Info/GROBJTYPE`, связи `FP/LP/PL`, подписи), второго рендерера нет. `FinishCatalog` считает SHA-256 файла (отпечаток редакции) и предупреждения: пустые шаблоны, `DEFPOUID` без шаблона, неразрешённые соединения, библиотеки-источники (`TACSfbl`, `Системная`, `Пользовательская`). Перечень читает `Services/ScadaTechObjectReader.cs` (ClosedXML): шапка ищется по `ScadaTechObjectService.RussianHeaders`/`FieldNames` (в формате F12 это строки 3 и 4 — берётся нижняя, иначе строка имён попала бы в данные), порядок A..T — резервный. Окно: дерево «группа → тип», шаблоны типа, вкладки «Структура схемы»/«Связи (FP/LP/PL)»/«Состав типа (ISA)»/«Каналы типа»/«Тех.объекты (TEHOBJ)», кнопки «Открыть библиотеку…», «Открыть перечень…», «Показать схему…», «Схема по выбранной строке». Меню — `MainViewModel.ScadaPouGenerationCommand` → `OpenScadaPouGenerationWindow` → `MainWindow.xaml.cs:ShowScadaPouGeneration`. Границы формата: тел внешних блоков в экспорте нет, штатного экспорта экземпляра POU нет — модуль только показывает структуру. Эталон — `Work\_Генерация POU по таблице техн.объектов\Библиотека.xml`: 48 типов / 3 группы / 241 шаблон / 7 983 примитива / 3 827 соединений / 58 неразрешённых в 24 шаблонах / 7 пустых / 8 типов без `DEFPOUID` / 560 ISA / 1 623 канала / 1 370 HMI. Смоук — тест 40, итог 812 проверок.
- **F143 (1.50):** исправлена **неверная привязка карточек** Modbus-блоков: блок `.DataIn[i]`/`.DataOut[i]` мастера AOR32/DOR ссылался на карточку **чужого** объекта (`_MB_1130_K_301B_AIR32_M` вместо `_MB_1130_K_301B_AOR32_M`) — в реальном прогоне 1130-K-301B это 120 блоков в `…AOR32_…_8.xml` и 106 в `…BOOL_DOR_…_10.xml`. Причина: `WriteProtocolSplit` генерирует пару (Controller, Station) несколькими проходами по мастер-шаблонам (F123), и `ShiftSettingsForSecondPass` вычислял `BaseCardId` через `MaxIntAttr(first.PousXml, "cardId")`, который читал атрибут у `<Block>` — а `cardId` лежит в `<Block><Params cardId="…">`, поэтому функция всегда возвращала 0: второй проход начинал счётчик карточек с того же значения, `MergeSplitResults` перенумеровывал его карточки (`cardRemap2`), а `MasterMeta` оставался со старыми `cardId` — data-генерация (`ScadaDataOutXmlService.ApplyBindingSubstitutions`) подставляла их в `.DataIn`/`.DataOut`. Исправление: `ShiftSettingsForSecondPass` использует `MaxCardId` (`Block/Params/@cardId` + `rec ISACARDSINFO/@ID`) и сдвигает `BaseCardId` за первый результат; `MergeSplitResults` пересчитывает `MasterMeta` второй группы по карте перенумерации и сверяет метаданные с фактическими мастер-блоками склеенного `PousXml` (`SyncMasterMetaWithPousXml` — при расхождении правит по документу + предупреждение); `WriteMulti` пишет в `ISACARDSINFO` только карточки, реально используемые блоками файла (было 7–14 лишних `rec` на data-файл — лишние переменные POU при импорте); отсутствие мастера в метаданных даёт предупреждение `F143` вместо молчаливой подстановки шаблонного `cardId`. Новый `Services/ScadaCardAuditService.cs` (`Audit`/`AuditFiles` → `CardAuditReport`: блок с `cardId` без `rec`, `rec.Info` ≠ база имени блока (F109; допускаются члены объекта и суффикс уникализации `_2`), дубли `rec/@ID`, неиспользуемые карточки, карточка на блоки разных объектов) и кнопка **«Проверить привязку карточек…»** в окне «Генерация блоков Modbus» (`ScadaModbusBlocksViewModel.CardAuditCommand`/`AuditCards`: файлы последнего экспорта, иначе — выбранная папка; ошибки — в красную панель и журнал). Проверено на рабочей БД `BD Modbus 1130-K-301AB.accdb` (10 файлов, 8 288 блоков, 3 564 карточки): до исправления аудит — **226 ошибок и 84 неиспользуемые карточки**, после — **0 и 0**. Смоук — тест 41 (сценарий «два мастер-шаблона в паре + `BaseCardId` выше шаблонных `cardId`»), итог 829 проверок.
- **F144 (1.52):** модуль «Генерация технологических объектов на POU» стал рабочим. **Режимы** (`Models/ScadaPouObject.cs`: `ScadaPouMode`): «Технологические объекты» — генерация POU по перечню `TEHOBJ` (шаблон строки — поле **«Шаблон»**, `{var}` = **Марка**); «IO_LIST» — генерация логики по данным IO_LIST: привязки объектов шаблона + привязка **TYPNO → шаблон библиотеки**; генерация XML из IO_LIST в этом шаге **не выполняется** (следующий шаг F145). **Объекты шаблонов** (`Services/ScadaPouObjectService.Collect/CollectAll`): каналы 31 (`[TEXT]`), константы 34, вызовы 35/36/37 (`LIBNAME.TYPENAME`), подписи 1; агрегация `(GROBJTYPE, имя)` → `Occurrences`, порядок «страница → Y → X», безымянный канал → «канал #CardId». **Правила имени** (`ScadaPouObjectRules`): `{var}`/`{Var}`/`{VAR}` → марка; каналы без токена получают марку префиксом (`.IN0` → `МАРКА.IN0`, переключатель «Авто-префикс марки для каналов»); константы и вызовы ФБ не переименовываются; `NameSuffix` — окончание имени; при пустой марке токен сохраняется. **Шаблон по «Шаблон»** (`ResolveTemplate`): «Тип|Шаблон»/«Тип|ID» → уникальное имя шаблона → при неоднозначности (`Простой` в библиотеке — 6 шт.) шаблон по умолчанию с предупреждением → имя типа/ID → пустое поле берёт шаблон типа из «Тип объекта» → не найдено = пропуск с предупреждением. **Генерация** (`BuildPlan`, `ScadaPouGenResult.BuildFiles`): `OnePOU/@NAME` = Марка, `@Disc` = библиотечный тип, `IV` и подписи `OnePrim/PARAMS` с подстановкой марки; файлы делятся **по контроллерам** (поле «КОНТРОЛЛЕР», пусто → «БезКонтроллера») **и по шаблонам**: `Контроллер_Тип_Шаблон_N.xml` (F37-санитайзер, пагинация «POU в файле», 0 — все POU пары в одном файле); предпросмотр POU по строке — окном F128/F136. **Привязки объектов** (режим IO_LIST): `SCADA_TEMPLATE_VARS`, `Scope = pouobj`, ключ `Тип|ID`, новая колонка **`[Source]`** (`{var}`/`IO_LIST`/`Литерал`) + `IoColumn`/`Literal`/`NameSuffix`; `LoadBindings`/`LoadAllBindings`/`SaveBindings`/`ApplyBindings`; миграция старых баз в `EnsureServiceTables`, скоупы `masterobj`/`dataout`/`datain`/`logic` не затрагиваются. **TYPNO → шаблон**: отдельная таблица `SCADA_POU_TYPNO_MAP` (`Typno`/`Template`/`Note`), `LoadTypnoMap`/`SaveTypnoMap`/`ValidateTypnoMap` (не меняет правила F135 таблицы `SCADA_TYPNO_MAP`). UI: переключатель режима с пояснением, вкладки «Объекты шаблона (F144)» и «TYPNO → шаблон (F144)», панель «Подписи схемы / POU в файле / Предпросмотр POU по строке… / Сформировать XML по перечню…», отчёт генерации; `ScadaTechObjectReader` читает лист `TEHOBJ` и «Техн.объекты»; `MainWindow` передаёт модулю `AppServices`. Смоук — тест 42, итог 916 проверок.
- **F143.1 (1.51):** окно «Генерация блоков Modbus (XML)» падало при открытии с «Добавление значения в коллекцию типа `System.Windows.Controls.UIElementCollection` вызвало исключение»: при вставке кнопки «Проверить привязку карточек…» в `Views/ScadaModbusBlocksWindow.xaml` был затёрт **открывающий тег** `CheckBox` «Файлами: контроллер/станция/Typno», а его атрибуты остались «висячими» после самозакрывающейся кнопки — BAML собирал дерево некорректно. Разметка восстановлена (кнопка + прежняя галочка с ToolTip). Регресс в тесте 41: все `.xaml` проекта обязаны разбираться как XML, в окне F13 проверяется наличие `CardAuditCommand` и `CheckBox "Файлами: контроллер/станция/Typno"`.
- **F141 (1.48):** «Поля аудита…» — выбор полей, изменения которых пишутся в историю при импорте. Данные в таблицу пишутся **полностью всегда** (upsert/`mappedColumns` не меняются), набор ограничивает только записи `IO_LIST_Audit`. Модель `Models/AuditFieldSet.cs`: `Known` (все колонки профиля `ImportTargets.*.Columns`) + `Selected`, `IsAudited(field)` (поле вне `Known` — служебное событие, аудируется всегда), `Summary`/`ExcludedList`, `Serialize()`/`Parse()` (`v1:Tag;Title;…`; нет строки — все поля, `v1:` — ни одного). Единственная точка фильтра — `AuditService.Fields` + `IsFieldAudited` (действия `Insert`/`Update`/`Delete`; `CriticalError`, `MarkedDelete`, `Restore`, `Duplicate`, `TagCleaned`, «(все записи)», «Строка карты» пишутся всегда). Поток: `ImportOptions.AuditFields` → `ImportService` (установка + восстановление в `finally`, строка в журнал) и параметр `auditFields` в `ModbusImportService.Import(...)` (`ImportResult.AuditRows` считает только записанные строки). UI: кнопка «Поля аудита…» и подпись `AuditFieldsSummary` в окне импорта, окно `Views/AuditFieldsWindow.xaml` + `ViewModels/AuditFieldsViewModel.cs` (поиск, «Все», «Снять все», «Только привязанные», назначение поля из `Data/FieldDescriptions`). Хранение — новая служебная таблица `APP_SETTINGS` (`Services/AppSettingsService.cs`, ключ `AuditFields:{профиль}`, DDL в `Schema.cs`, создание/миграция в `EnsureServiceTables`; нет строки — все поля). Смоук — тест 39, итог 754 проверки.




- Таблица `IO_LIST` — 133 колонок; DDL и правила записи — в `IOclass.md` («DDL», «Правила записи (при импорте Excel)»). Реестр колонок в коде — `Data/FieldRegistry.cs`.
- **Идентичность тега:** `Tag + System + Plant` (Trim, регистр не важен). Уникальный индекс по `Tag` в таблице.
- `M_*`-поля — результат связывания с картой Modbus; **все SCADA-генераторы читают только их** (`M_PlcTag` обязателен для попадания в план).

### 5.2 Служебные таблицы (имена — константы `Data/Schema.cs`)

| Таблица | Назначение |
|---|---|
| `IO_LIST_Audit` | история изменений (append-only) |
| `APP_SETTINGS` | настройки приложения (ключ → значение, `SettingValue` MEMO); ключ `AuditFields:{профиль}` — поля аудита импорта (F141) |
| `IO_LIST_DublicateTag` | копии повторяющихся тегов |
| `MappingTemplates` | шаблоны маппинга Excel→колонки |
| `MODBUS_MAP` | карта адресации (Function 02/03/06 + Interface parameters) |
| `MODBUS_LINK_RULES` | ручные правила/маски связывания |
| `SCADA_TYPE_MAP` | соответствие типов IO_LIST → SCADA |
| `SCADA_TEHOBJ_SETTINGS` | настройки генерации «Тех.объекты» |
| `SCADA_LINK_SETTINGS` | настройки связывания |
| `SCADA_MB_SETTINGS` | **настройки генерации блоков (Name/Value)** |
| `SCADA_MB_SLAVE_RULES` | правила «станция → SlaveId» |
| `SCADA_MB_TEMPLATE` | XML-шаблоны в БД (режим «Код») |
| `SCADA_MASTER_TEMPLATES` / `SCADA_DATAOUT_TEMPLATES` / `SCADA_DATAIN_TEMPLATES` | шаблоны data-цепочек (мастер / чтение / запись) |
| `SCADA_TEMPLATE_VARS` | **маппинги шаблонов (скоупы `masterobj` / `dataout` / `datain` / `logic`)** |
| `SCADA_TYPNO_MAP` | правило Typno → шаблон привязок |
| `SCADA_ALGO_SETTINGS` / `SCADA_ALGO_TEMPLATES` / `SCADA_ALGO_BINDINGS` / `TYPNO` | типовые алгоритмы; **`SCADA_ALGO_TEMPLATES` — единственное хранилище логических шаблонов (F119)** |

- **Автамиграции:** `TableCreator.EnsureServiceTables` / `EnsureColumns` создают таблицы и недостающие колонки идемпотентно (ALTER TABLE ADD); повтор при сбое. Новую таблицу/колонку добавлять ТОЛЬКО через существующие механизмы (DDL-константа в `Schema.cs` + вызов в `EnsureServiceTables`), самодельных `CREATE TABLE` в бизнес-коде избегать.
- **F117 (описания Access):** при открытии базы `MainWindow` (после `AppServices`) вызывает `SchemaDescriptions.Ensure`; описания таблиц/полей (`IO_LIST`, `MODBUS_MAP`, служебные, `TYPNO`) записываются в DAO-свойство `Description`. Уже заполненные пользователем описания не перезаписываются; новые таблицы получают описания после `CreateDataTable` (MainWindow) и backup-копии. DAO выполняется в отдельном STA-потоке, сбой не блокирует открытие БД (пишется предупреждение в журнал).
- **F119 (хранилища шаблонов):** вид XML-шаблона определяется по телу (`ScadaDataOutXmlService.ClassifyTemplate`): логика (нет `.DataOut[`/`.DataIn[`) → **только** `SCADA_ALGO_TEMPLATES`, чтение → `SCADA_DATAOUT_TEMPLATES`, запись → `SCADA_DATAIN_TEMPLATES`. Сохранение/удаление/перенос при смене вида — через `ScadaTemplateStore` (не писать логику в data-таблицы напрямую!); `FilePath` = имя файла-источника без пути, `Version`/`SavedAt` — F81; миграция легаси — `MigrateLogicTemplates` из `ScadaAlgoService.EnsureTables`. **F119.1:** маппинг объектов логики — `SCADA_TEMPLATE_VARS` со `[Scope]='logic'` (`ScadaTemplateStore.ScopeLogic`), не `dataout`; строки переносятся при смене вида шаблона и при удалении, легаси мигрирует при открытии БД. **F119.2:** «Сохранить настройки» не создаёт именованный шаблон, если `DataOutTemplateName` указывает на удалённый шаблон (`ScadaTemplateStore.Exists`), имя очищается со статусом; при удалении шаблона `ForgetDeletedTemplate` чистит имя/код редактора/`SCADA_MB_TEMPLATE` «dataout». **F119.3:** экспорт больше не зависит от наличия основного шаблона: `PickDataTemplateContext` выбирает контекст «основной → логика (ALGO) → чтение (DATAOUT)», поэтому data/logic-файлы генерируются по правилам Typno и без основного шаблона (раньше — молча «простые привязки»). **F119.4:** статус data-шаблонов (F98) ищет имя правила Typno во всех трёх хранилищах — чтение (DATAOUT), запись (DATAIN, выходные сигналы), логика (ALGO), поэтому правила вида `AOR16 → MB_AO_WORD16K_RES` больше не дают ложное «не найден»; в строке показан источник. **F119.5:** логические шаблоны, привязанные правилами `SCADA_TYPNO_MAP`, применяются только по своим правилам; к любому Typno добавляются лишь «глобальные» логические шаблоны без правил — устранено наложение цепочек `MB_DI_TO_LOOP` и `MB_LOOP_TO_DO` в каждом файле. **F119.6:** строгая привязка — цепочки только по шаблонам правил Typno; логика без правила не применяется (историческое F112-поведение только для `typnoMap == null`) и показывается в статусе как «⚠ логика без правила Typno»; Typno без правила → F33. **F119.7:** логика генерируется **по записям IO_LIST**, адрес Modbus не используется: одна цепочка на запись с Typno, отдельные файлы по (Typno, шаблон, контроллер, станция); в файлах блоков/чтения/записи логики нет, записи логики помечаются `M_GEN_STS`. **F119.8:** режим шаблона `Mode` («Адрес»/«Адрес/бит»/`Tagname`) в ALGO/DATAOUT/DATAIN (логика по умолчанию Tagname, data — «Адрес»); генерация по записям — только для Tagname; режим редактируется в перечне «Data-шаблоны» и сохраняется сразу; настройка `LogicByControllerOnly` — логика 1 файлом на контроллер (станции игнорируются). **F119.9:** режим шаблона сокращён до «Адрес»/`Tagname` (`TemplateModes`, `TemplateModeOf` нормализует пусто и легаси `Адрес/бит`→«Адрес», data+`Tagname`→«Адрес»; `SaveTemplateMode` пишет нормализованное значение; миграция — `ModeFixed`). Режим объекта («Адрес»/«Адрес/бит»+бит) — только у data-шаблонов: у `Tagname`-шаблона `MbDataTemplateVarRow.ModeEditable=false`, колонки «Режим»/«Бит» пустые/disabled, `ApplyBitModeDefaults` пропускает строки, маппинг сохраняется без `BitMode`/`BitNo`, `ExportLogicFiles` вызывает `WriteMulti(..., noBitBinding: true)` (F75/F80 не применяются); `SaveTemplateMode` перечитывает объекты, списки обновляют `Mode` in-place. **F119.10:** синтетические пакеты логики заполняют `ColumnValues` (колонки первой записи группы + авторитетный `Typno`), поэтому токены `{M_SlaveStation}`/`{ИмяКолонки}`/`{Typno}` в `DataOutPouNamePattern` снова разрешаются (раньше все логические файлы получали литерал `MB_M_SlaveStation_data_Typno`). **F120:** «Эталон (Disc)» в `SCADA_TYPNO_MAP` может быть пустым — эталон выбирается по `M_DataType` привязки (`MapTypeKey`: BOOL/bit→BOOL, Floating→REAL, 32/64-Bit→DINT, иначе INT); `SaveTypnoMap`/`BuildDataMaps`/`CountUnmappedTypno`/`BuildDataTemplatesText` не отбрасывают такие правила, явный эталон приоритетен, статус F98 помечает «(эталон по типу)».

- **Персист настроек (общий паттерн):** таблица `Name/Value` (одна строка = одна настройка). Ключи перечислены в `ModbusBlockPlannerService.SettingKeys` (см. §6.3), `LoadSettings()` читает с ретраями (3 попытки при блокировке), `SaveSettings()` пишет и удаляет устаревшие (`ObsoleteSettingKeys`). При добавлении настройки: **свойство в класс настроек (INPC + Clone) → ключ в SettingKeys → Load → Save → UI → тест roundtrip**.

## 6. SCADA-генератор блоков Modbus (главный конвейер)

Это самая сложная и востребованная область проекта. Все недавние фичи (F85–F110) — здесь.

### 6.1 Что генерируется

Файл XML с корнем **`<BufScadaPOUS>`** — блоки опроса Modbus TCP/RTU + data-цепочки для импорта в SCADA. Полная расшифровка формата — `SCADA_XML_STRUCTURE.md` §3. Минимальный скелет:

```xml
<BufScadaPOUS>
  <Common .../>
  <OnePOU NAME="..." isFBD="1">
    <ISAGraf>
      <Blocks>
        <Block GROBJTYPE="31" Info="_TAG" T11ID="1000001">
          <Graphics X="..." Y="..." WIDTH="..." HEIGHT="..."/>
          <Params T11Text="_TAG" CI="1" CO="1" VMODE="0" IsaObjId="885" cardId="2000001">
            <IV>6(FALSE),TRUE,...</IV>
          </Params>
        </Block>
      </Blocks>
      <Links>
        <Link ...>
          <PointList PL="(x,y);(x,y);"/>
          <FirstPoint FP="T11ID|True|Result|0,0,0,0"/>
          <LastPoint  LP="T11ID|True|0|0,0,0,0"/>
        </Link>
      </Links>
    </ISAGraf>
  </OnePOU>
</BufScadaPOUS>
```

Ключевые инварианты:
- **`T11ID` и `cardId` должны быть уникальны в пределах файла** (split-экспорт не переиспользует ID; базовые значения — настройки `BaseT11Id`/`BaseCardId`).
- Порядок детей `<Params>`: `T11Text, CI, CO, VMODE, IsaObjId, cardId` → `<IV>`.
- `FP`/`LP` ссылки обязаны указывать на существующие `<Block T11ID>`; при удалении блока **удалять все связи с ним и примитивы `[TEXT]`, ссылающиеся на него** (иначе «висячие» ссылки = битый импорт в SCADA).
- Имя блока в `Info`/`T11Text` = итоговое имя объекта (марка тега, константа или имя мастера).

### 6.2 Конвейер (окно F13 `ScadaModbusBlocksWindow`)

1. **Источник:** точки текущей таблицы с заполненным `M_PlcTag` (режим «Адрес»/«Адрес/бит», режимы чтения; функции 06/15/16 пропускаются).
2. **План** (`ModbusBlockPlannerService`): группировка по (IP, порт, функция) → сортировка по адресу → пакеты по политике (`Contiguous`/`Cover`/`FixedSize`) с лимитом `min(MaxCount, 123 регистров / 246 бит)`; резервный twin-пакет (`M_SlaveIdBackup`, колонки `M_BusBlockRes`/`M_BusDataOutRes`).
3. **Мастер-блоки** (`ScadaTemplateXmlService`): XML-шаблон (файл или БД) → копия на пакет → подмена токенов `{main}/{reserve}`, имя мастера пакета, **перечень «Объекты мастер-шаблона»** (скоуп `masterobj`: имя = автоимя мастера + окончание `NameSuffix`, значение = колонка IO_LIST или литерал → `<IV>`). **F123:** мастер-шаблон можно задать на Typno (`SCADA_TYPNO_MAP.MasterTemplate` → `WriteProtocolSplit(templateByPacket)`; приоритет над шаблоном станции F29 и протоколом TCP/RTU).
4. **Data-цепочки** (`ScadaDataOutXmlService`): data-шаблон (Data_Out/Data_In) копируется по числу сигналов пакета; канал имени (колонка/шаблон → `Info`), канал значения (литерал → `<IV>`), **биты** (M_Bit → марка с номером бита; режим «Адрес/бит»; default из Literal/Typno; запрет зашитого FALSE — F97), **F105** (удаление непривязанных битовых объектов при включённой настройке).
5. **Экспорт** (`ScadaTemplateXmlService.Export/ExportSplit`): split-по файлам, анти-наложение кластеров, зазоры (`DataChainGap`, `DataPacketGap`), комментарии POU (`PouCommentPattern`), превью в окне.

### 6.3 Настройки F13 (`ScadaMbGenSettings`, таблица `SCADA_MB_SETTINGS`)

Полный список ключей (`ModbusBlockPlannerService.SettingKeys`, L687–701):
`Policy, MaxCountRegisters, MaxCountBits, MaxGap, DefaultPort, DefaultSlaveId, DefaultTimeoutMs, TemplateMode, TemplateFilePath, MasterTcpTemplateName, MasterRtuTemplateName, DataOutTemplateMode, DataOutTemplateFilePath, BlockNamePattern, BlockNamePatternRtu, FormatAddress, DataOutTemplateName, BlockNamePatternReserve, BlockTokenReserve, PouNamePattern, DataOutPouNamePattern, BaseT11Id, BaseCardId, ColumnsPerRow, RowStep, ColumnStep, DataChainGap, PouCommentPattern, DataOutPouCommentPattern, DataPacketGap, DataChainStep, RemoveUnboundBitObjects`.

Правила:
- Класс настроек — `ScadaMbGenSettings` (`Models/ModbusBlockPlan.cs`, L764+): свойства с INPC, **обязательно обновлять `Clone()`** при добавлении свойства.
- Default нового флага — **false** (без побочных эффектов для существующих пользователей).
- Устаревшие ключи — в `ObsoleteSettingKeys` (удаляются при Save).

### 6.4 Маппинги шаблонов (`SCADA_TEMPLATE_VARS`)

Таблица: `Template`, `Scope` (`dataout` | `datain` | `masterobj`), `Key`, `IoColumn`, `Literal`, `NameSuffix`, `BitMode`, `BitNo` (состав колонок — DDL в `IOclass.md`, «DDL служебных таблиц генерации блоков»).

- **Скоупы `dataout`/`datain`:** ключ = имя объекта шаблона; канал имени (`IoColumn` → колонка IO_LIST, либо строковый шаблон `{Кол}` → `Info`/`T11Text`), канал значения (`Literal` → `<IV>`). Неразрешённая колонка/пустой маппинг = предупреждение, не тихая подстановка.
- **F145 — plan-owned колонки:** четыре поля привязки (`M_BusBlock`, `M_BusDataOut`, `M_BusBlockRes`, `M_BusDataOutRes`) в колонках IO_LIST пишутся **только** кнопкой «Записать привязки в IO_LIST» и могут отставать от плана (смена `BlockNamePattern`, суффикс уникальности, снятие резерва). Поэтому все резолвы `{ИмяКолонки}` берут их из **плана** через `ModbusBlockPlannerService.PlanColumns(binding, packet, overrides, warnings, warned)`: `M_BusBlock` = `MbBinding.BlockName`, `M_BusDataOut` = `DataOutExpr`, резервная пара = `packet.ReserveTwin?.MasterName` / `ReserveBlockName` + `ReserveDataOutExpr`; **пусто в плане — колонка убирается** (неразрешённый токен даёт F33/F44 вместо ссылки на несуществующий блок), **расхождение с IO_LIST — `F145:` один раз на (пакет, колонку)**. Точки вызова: `ScadaDataOutXmlService` (`ApplyBindingSubstitutions` для var-объектов и приёмников, `ApplyPrimTextSubstitution` для `[TEXT]`), `ScadaTemplateXmlService` (F38-тексты, F52 объекты основного шаблона, F101 объекты мастер-шаблона). Прочие колонки (`M_Marka`, `M_Bit`, …) берутся из точки привязки как раньше.
- **Скоуп `masterobj` (F101–F104):** ключ = имя мастер-объекта шаблона; `NameSuffix` — окончание имени (`_MB_X_MAIN` + `.Busy`; пустое — окончание из самого шаблона), `IoColumn`/`Literal` — значение. В гриде окна — «Объекты мастер-шаблона», команды Fill/Save (`ScadaModbusBlocksViewModel.FillMasterObjectVars/SaveMasterObjectVars`). **F150:** в гриде есть read-only колонка «По шаблону» — `MbDataTemplateRow.DefaultEnding` (`MasterTemplateObject.DefaultEnding` = хвост шаблонного имени после имени мастера), пересчитывается `RefreshMasterObjEndings()` при выборе шаблона/загрузке/«Заполнить из шаблонов»; в БД не пишется, поэтому «Окончание» можно оставлять пустым (тогда берётся хвост шаблона), а заполненное окончание заменяет хвост.
- **F149 — замена шаблона при импорте:** «Из файла…» в окне F13 (`ScadaModbusBlocksViewModel.ImportDataTemplateFile` / `ImportMasterTemplateFile`) для уже существующего имени сначала спрашивает о замене (`ReplaceTemplateQuestion`, решение — `ConfirmTemplateReplace`, по умолчанию `MessageBox`); «Нет» — в БД ничего не пишется. После замены версия и время импорта обновляются и сразу видны в перечне (`MbDataTemplateRow` — INPC, `LoadDataOutTemplateList` копирует `Version`/`SavedAt`), ревизия сквозная (`ScadaTemplateStore.MaxVersion` — максимум по ALGO/DATAOUT/DATAIN, поэтому смена вида шаблона не сбрасывает её в 1). Маппинг объектов чистится по составу нового тела: `ModbusBlockPlannerService.PruneTemplateVars` оставляет только совпавшие по имени объекты (значения сохраняются), исчезнувшие строки удаляются, легаси-строки и чужие шаблоны не трогаются, пустой набор (тело не разобрано) — no-op; та же чистка в `SaveTemplateCode`. Объекты нового тела появляются в перечне через тихий `FillDataTemplateVarsCore(true)`.
- Общие точки подмены: `ApplyMasterObjMapping101` (ScadaTemplateXmlService), `SubstituteWithMasterMapping`, `ApplyMasterObjectSuffix`, `ApplyMasterObjMapping101` учитывает разбор префикса до токена мастера (баг F102/F103).
- **F150 — имя мастера в шаблоне произвольное:** подмена идёт по `Info` блока-мастера (не по имени объекта библиотеки), поэтому `Name_pack_tcp_maine.Error` → `<имя пакета>.Error`, `…_LINK` → `<имя пакета>_LINK`; `FindMasterElements(blocks, recs, out masterNote)` дополнительно опознаёт мастера по объекту библиотеки с `MASTER` в имени (`LooksLikeMasterObjectName`), когда строгий `MB_TCP_MASTER`/`MB_RTU_MASTER` не найден, и пишет примечание `F150:` в `TemplateInfo.Note` (видно в сводке шаблона).
- ВАЖНО: **канал имён data-шаблонов НЕ переименовывает объекты с токенами мастера** — это отдельная логика мастер-объектов.

### 6.5 Биты и марки (F75/F12/F96/F97/F105)

- **F75 `TagNameFor`:** превращает марку тега в имя SCADA — **добавляет ведущий `_`**, если марка содержит `_` (`TAG_ONE` → `_TAG_ONE`). Это проверено смоук-тестом 11 — учитывать при ожиданиях.
- Битовый сигнал: колонка `M_Bit` (номер бита 0..15), режим «Адрес/бит», настройка «Смещение битов» (`M_Bit_Offset`). Объекты `Bit0..Bit15` шаблона заменяются на марку сигнала с этим битом.
- **F97:** запрет зашитого литерала `FALSE` в `Info` — по умолчанию пишется имя объекта.
- **F105/F110:** настройка `RemoveUnboundBitObjects` (default false): битовый объект (var, приёмник или битовый корень write/simple-эталона), у которого марка не привязалась (нет точки с нужным `M_Bit` либо пустая `M_Marka`), удаляется из data-цепочки **вместе со связями, подписями `[TEXT]` и карточкой**; предупреждение F105. Строка маппинга `{M_Marka}` или литерал сама по себе не считается привязкой; объект сохраняется только в режиме «Адрес». Реализация: `ScadaDataOutXmlService.ApplyBindingSubstitutions` возвращает `bool`; решение об удалении принимается до резолва маппинга и создания карточки, вызывающий код при `false` не добавляет клон в POU и ведёт `removedT11` для обрезки связей/примитивов.

### 6.6 Именование и санитизация

- Все генерируемые имена проходят санитизацию: спецсимволы (кроме точки «.» — F106: точка нормальна и не заменяется) → `_`, двойные `_` → один, предупреждения в панель.
- Паттерны имён блоков/POU (`BlockNamePattern`, `PouNamePattern`…) поддерживают токены `{ИмяКолонки}`; ведущий `_` паттерна не пропускается.
- POU создаётся по шаблону (ID/POUNum из шаблона, холст по bbox).

## 7. Прочие генераторы (кратко)

- **F12 «Тех.объекты»** (`ScadaTechObjectService`, окно `ScadaTechObjectsWindow`): `.xlsx` лист `TEHOBJ`, шапка 4 строки, 20 колонок; Марка из поля (по умолчанию `Tag`) с `_` вместо `-`; Тип объекта через `SCADA_TYPE_MAP`; источник — точки с `M_PlcTag`. **F120.1 (UI):** сохранение `SCADA_TYPE_MAP` — кнопка «Сохранить» в группе «Типы данных IO List → SCADA» рядом с «Добавить»/«Удалить» (та же `SaveMappingsCommand`). **F121:** строка с пустым «Тип в IO List» — тип по умолчанию для точек без `M_DataType` (`MapDataType` fallback; сохраняется `SaveTypeMappings`). **F121.1:** таблица группы типов снова видна (`DockPanel LastChildFill=False`, `Dock=Top` у грида и пояснения). Спецификация колонок — файл «Генерация технологических объектов Modbus.md».
- **F65 типовые алгоритмы** (`ScadaAlgoService`/`ScadaAlgoXmlService`, окно `ScadaAlgoInstancesWindow`): экземпляр = контур `Loop`; марки через привязки «сигнал шаблона → строка TYPNO» + маски `MarkFor`; пагинация файлов (`InstancesPerFile`, `IdStride`); гейты: валидность шаблона, наличие TYPNO, корректность привязок (без частичной генерации).
- **Импорт/связывание** (§3–§5 ТЗ.md): окна `ImportWindow` (профили IO_LIST/MODBUS_MAP), `ModbusAddressingWindow` (обновление связей/адресации, редактор масок). Связывание: `ModbusLinkService` + `MaskPattern`, состояния LinkState («привязано», «привязано частично», «привязано не по полным совпадением!», «не привязано»).

## 8. UI: устройство окон и добавление элементов

- Окна WPF в `Views\` (XAML + code-behind), VM в `ViewModels\`. DataContext создаётся в code-behind окна; наружу VM отдаётся через свойство.
- Окно F13 (`ScadaModbusBlocksWindow.xaml`) — крупнейшее: `GridSplitter`-разделение секций (настройки / шаблоны / превью), вкладки (① мастер-объекты, data-шаблоны, Typno, SlaveId-правила), гриды `DataGrid` с `ItemsSource`-привязками к `ObservableCollection`, панель ошибок (красная) + журнал, именованные профили настроек, превью пакетов master-detail. **F122:** в таблице «Станции slave» есть «Добавить» и «Удалить» (`DeleteRuleCommand`); изменения сохраняются общей кнопкой «Сохранить настройки» (F150 — отдельная кнопка «Сохранить правила SlaveId» удалена как дубликат).
- Сетка настроек F13: строка = `RowDefinition`, лейбл + элемент (TextBox/CheckBox/ComboBox) в двух колонках; **добавление элемента = +1 `RowDefinition`** (так делалось для F105, чекбокс в строке 19).
- Чекбокс настройки: `<CheckBox IsChecked="{Binding Settings.RemoveUnboundBitObjects, Mode=TwoWay}" .../>` — свойство в `ScadaMbGenSettings` обязано быть INPC.
- Стили — `Resources/Styles.xaml`; новых ресурсов без нужды не заводить.
- Тултипы — по-русски, раскрывающие поведение (как у F105).

## 9. История F-вех (шпаргалка по зонам)

F-нумерация — исторические метки задач (с версии 1.0 нумерация версии отдельная, `AppInfo.Version`; F-метки остаются в коде/IOclass.md). Полные описания — в `IOclass.md` (разделы F34…F117) и `ТЗ.md`.

| Метка | Суть | Ключевые файлы |
|---|---|---|
| F1 | ядро: открытие БД, таблицы, CRUD | AppServices, TableCreator |
| F2 | импорт: замена документов, дубликаты, W-коды | ImportService |
| F7 | аудит INSERT/UPDATE | AuditService |
| F8 | карта Modbus: импорт Register Table | ModbusMapService |
| F9 / F9.11 | связывание + маски + UpdateAddressing | ModbusLinkService, MaskPattern |
| F12 | генерация «Тех.объекты» | ScadaTechObjectService |
| F13–F16 | генерация блоков: план, шаблон, SlaveId, Typno | ModbusBlockPlannerService, ScadaTemplateXmlService |
| F20 | политики пакетов/лимиты | ModbusBlockPlannerService |
| F34 | автозаполнение входов мастера, фикс маппинга приёмника | ScadaTemplateXmlService |
| F37 | ObjectTag из PlcTag | ModbusMapService |
| F61–F64 | комментарии POU, зазоры, шаг цочки | ScadaMbGenSettings |
| F65 | типовые алгоритмы | ScadaAlgoService/ScadaAlgoXmlService |
| F68/F69 | reserve-имя и reserve-токен мастера | ScadaTemplateXmlService |
| F75 | TagNameFor: ведущий `_` у марки с `_` | ScadaDataOutXmlService |
| F80 | карточки data-объектов (F97/F80 ветка) | ScadaTemplateXmlService |
| F85–F95 | превью/шаблоны/обратная запись IP/маски/удаление мёртвого кода | VM F13 |
| F96/F97/F98 | битовый маппинг, запрет FALSE, превью data-шаблона | ScadaDataOutXmlService |
| F100 | новое окно генерации (F100-серия) | Views/VM |
| **F101–F104** | перечень «Объекты мастер-шаблона» (`masterobj`, `NameSuffix`), баги имён `_MAIN.BUSY.Busy` | ScadaTemplateXmlService, VM, Test8/10 |
| **F105** | удаление непривязанных битовых объектов (настройка default off) | ScadaDataOutXmlService, ModbusBlockPlan, XAML, Test11 |
| **F111** | split IP/mask/port columns, controlled IO_LIST read/write, compact station headers | ModbusBlockPlannerService, VM F13, XAML |
| **F110** | F105: `{M_Marka}`/литерал не считаются привязкой марки; карточка не создаётся до удаления | ScadaDataOutXmlService, Test11 |
| **F112** | data-шаблоны без DataOut/DataIn → «Логика»; дополнительные non-Modbus цепочки для любого Typno | ScadaDataOutXmlService, VM F13, Test11 |
| **F113** | M_Address «регистр+бит» → M_Bit; кнопка в окне Modbus (все строки) и в главном окне (выбранные) | ModbusAddressParser, ModbusLinkService, MainWindow, VM F99, Test14 |
| **F114** | маска: `&` — только граница, `-` — только литералом; обновлена маска по умолчанию | MaskPattern, Test4, окно F99 |
| **F115** | master-объекты Modbus больше не смешиваются с объектами логических data-шаблонов; очистка старых F52-строк | VM F13, ModbusBlockPlannerService, Test15 |
| **F116** | «Сохранить настройки» не теряет имена шаблонов в правилах Typno; referenced-имена остаются в списке ComboBox | VM F13, Test16 |
| **F117** | Access-описания таблиц и полей (IO_LIST, MODBUS_MAP и служебные) заполняются при создании/открытии БД; существующие пользовательские описания не перезаписываются | SchemaDescriptions, Test17 |
| **F138** | сигналы, удаляемые импортом, переносятся в `IO_LIST_DEL` (полная копия строки + исходный ID) | IOListRepository.MoveAllToDeleted, TableCreator.EnsureDeletedTable, Test36 |
| **F139** | идентичность документа «файл + вкладка» через `DocumentRef` (пробелы/NBSP/регистр), W009 вместо «тихого нуля» | DocumentRef, IOListRepository.MarkMissingTagsForDeletion, Test37 |
| **F140** | окно «Архив IO_LIST_DEL» (+`SRC_ID`/`SRC_Table`) и восстановление строк в таблицу | DeletedArchiveWindow/VM, IOListRepository.RestoreIdsFromDeleted, Test38 |
| **F141** | «Поля аудита…» — выбор полей, изменения которых пишутся в `IO_LIST_Audit` (данные пишутся полностью); набор в `APP_SETTINGS` | AuditFieldSet, AuditService.Fields, AuditFieldsWindow/VM, AppSettingsService, Test39 |
| **F145** | план — источник истины для `M_BusBlock`/`M_BusDataOut`/`M_BusBlockRes`/`M_BusDataOutRes`: токены `{M_BusBlock}` и др. в объектах шаблонов резолвятся по плану, расхождение с IO_LIST — предупреждение F145 (иначе `..._AI32_LINK` вместо `..._AI32_M_LINK`) | ModbusBlockPlannerService.PlanColumns, ScadaDataOutXmlService, ScadaTemplateXmlService, Test43 |
| **F146** | выгрузка аудита в Excel «по полям»: `<источник>_Audit.xlsx` (источник — фильтр «Файл», иначе имя базы), первый лист «Сводка» (строка «поле — N» на каждое поле — гиперссылка на вкладку поля; Excel допускает одну ссылку на ячейку, поэтому сводка строками, а не одной многострочной ячейкой; ниже — счётчики действий и «Итого — N»), далее вкладка на каждое поле (`Tag/Поле/Было/Стало/Действие/…`); имена вкладок санитизированы и уникальны. **F146.2:** первой колонкой сводки и вкладок полей идёт **имя файла полученных данных** (`AuditFieldExport.FileHeader`/`FileLabel`: один файл — как есть, несколько — перечисление по алфавиту; `SummaryFileColumn=1`, `SummaryLabelColumn=2`, `SummaryActionsColumn=3`), итоги в конце сводки — как есть. Точки входа: кнопка окна истории, меню и тулбар главного окна (`AuditExportCommand`) | Models/AuditFieldExport.cs, ExcelExportService.ExportAuditByFields, HistoryViewModel, MainViewModel.AuditExportCommand, HistoryWindow.xaml, MainWindow.xaml(.cs), Test44 |
| **F147** | переименование тегов при импорте: удалённые сигналы (`IO_LIST_DEL`) сопоставляются с добавленными по связанным полям (замаппленные колонки без `Tag`/`Code`/`PTag_*`/`REV_*`, нормализация, процент = совпало/сравнено), порог из `APP_SETTINGS` (`TagRename:{профиль}`) — автоприменение, иначе окно анализа с парами по убыванию % и отличиями; склейка с сохранением ID старой строки (новая удаляется, поля файла переносятся, `M_*`/`CBL_*`/`EQP_*` остаются), аудит `TagRenamed` + `MatchPercent` (F147.1 — только `Tag` и поля данных: генерируемые `PTag_*`/`REV_*` в историю не пишутся), `Update` по отличиям, `Restore`, `Delete` поглощённой | Models/TagRenameSettings.cs, Models/TagRenameCandidate.cs, Services/TagRenameMatcher.cs, Services/TagRenameService.cs, IOListRepository.MergeRenamedTags, ImportService.ApplyTagRename, ImportViewModel/ImportWindow, TagRenameWindow/ViewModel, AuditService/Schema/TableCreator (MatchPercent), HistoryWindow, ExcelExportService, ReportBuilder, Test45 |
| **F149** | замена шаблона при импорте: «Из файла…» для уже существующего имени спрашивает о замене (Да/Нет, отказ ничего не пишет), после замены обновляются версия/время импорта (INPC `MbDataTemplateRow` + копирование `Version`/`SavedAt`), ревизия сквозная по трём таблицам шаблонов (`ScadaTemplateStore.MaxVersion`), из `SCADA_TEMPLATE_VARS` удаляются строки объектов, которых нет в новом теле (`PruneTemplateVars`, совпавшие имена сохраняют колонку/литерал/режим; легаси и чужие шаблоны целы; неразобранное тело — no-op), та же чистка в окне «Код»; из окна F13 убраны внутренние линии-разделители (`GridSplitter` 4 px) — остался разделитель левой/правой панелей | ScadaModbusBlocksViewModel.ImportDataTemplateFile/ImportMasterTemplateFile/ReplaceTemplateQuestion/ConfirmTemplateReplace/VarsOfTemplateBody/PruneTemplateVarsForBody, Models/ModbusBlockPlan.cs (MbDataTemplateRow INPC), ModbusBlockPlannerService.PruneTemplateVars, ScadaTemplateStore.MaxVersion, Views/ScadaModbusBlocksWindow.xaml, Test47 |
| **F148** | перечень тех.объектов читается из `.xls` (Excel 97-2003, BIFF8/OLE2) — основной формат заказчика, и из `.xlsx`: `SheetGridFactory` определяет формат по сигнатуре (NPOI/HSSF или ClosedXML), значения приводятся к тексту Excel; лист ищется по имени `TEHOBJ`/алиасу, иначе по распознанной шапке F12 (в файлах заказчика лист `Sheet1`, а `TEHOBJ` — значение колонки «Раздел»); ошибки перечисляют листы, `.xls`-HTML получает подсказку пересохранить | Services/SheetGrid.cs, ScadaTechObjectReader.PickSheet, ScadaTechObjectReader.Format/SheetPickedByHeader, ScadaPouGenerationViewModel/ScadaPouGenerationWindow.xaml, IO_PJT.csproj (NPOI 2.8.1), Test46 |
| **F150** | одна кнопка сохранения и любое имя мастера в шаблонах: «Сохранить правила SlaveId»/«Сохранить сопоставление Typno» убраны (дублировали `SaveAllSettings`, а их статусы затирались) — `SaveRulesCore`/`SaveTypnoMapCore` возвращают счётчики, статус «Настройки сохранены (правил SlaveId: N, сопоставлений Typno: M)»/«Ошибка сохранения: …»; имя блока мастера в шаблоне может быть любым (`Name_pack_tcp_maine`) — подстановка идёт по `Info` блока, хвост сохраняется (`.Error`, `.Busy`, `_LINK`); fallback распознавания мастера — объект библиотеки с `MASTER` в имени (`MB_MODBUS_MASTER`), примечание `TemplateInfo.Note` в сводке; в гриде «Объекты мастер-шаблона» колонка «По шаблону» (`MbDataTemplateRow.DefaultEnding`, в БД не пишется) — «Окончание» можно не заполнять, заполненное по-прежнему заменяет хвост (F109 для `T11Text`) | ScadaModbusBlocksViewModel (SaveAllSettings/SaveRulesCore/SaveTypnoMapCore/RefreshMasterObjEndings/FillMasterObjectVars), Models/ModbusBlockPlan.cs (DefaultEnding), ScadaTemplateXmlService (FindMasterElements + masterNote, LooksLikeMasterObjectName, TemplateInfo.Note), Views/ScadaModbusBlocksWindow.xaml, Test48 |
| **F152** | «рука» и зум колесом мыши в предпросмотре POU (`TemplatePouPreviewWindow`): переключатель «✋ Рука» (`HandCheck`) — в режиме панорамирования левая кнопка тянет холст (`CaptureMouse`, `PouPreviewNavigation.PanOffset` → `ScrollToHorizontalOffset/VerticalOffset`, порог `DragThreshold = 3 px`, курсоры `Hand`/`SizeAll`, `EndPan` по отпусканию/`LostMouseCapture`); колесо мыши масштабирует **без Ctrl** шагами списка «Масштаб» 50…200 % (`ZoomStepAfterWheel`, «Fit» не выбирается) с сохранением точки под курсором (`ContentCoordinate` + `ZoomAnchorOffset`, затем `UpdateLayout` + прокрутка); арифметика вынесена в `Services/PouPreviewNavigation.cs` (тестируется без WPF); при выключенной «руке» поведение прежнее | Services/PouPreviewNavigation.cs, Views/TemplatePouPreviewWindow.xaml(.cs), Test49 |
| **F153** | руководство пользователя в HTML и кнопка «Help»: файл `IO_PJT/Help/manual.html` (15 разделов, оглавление, CSS + `@media print`; импорт/аудит/архив/SCADA/предпросмотр/ошибки/FAQ) включён в проект как `Content` с `CopyToOutputDirectory=PreserveNewest` — лежит рядом с exe; `Services/HelpService.cs` ищет файл в каталоге программы и до 6 уровней вверх, `Exists`/`Open` открывают его в браузере по умолчанию (`Process.Start` + `UseShellExecute`, без WebView2/IE), ошибка — понятным текстом; в главном окне кнопка «❓ Help» и пункт «Справка → Руководство пользователя (HTML)…» (`HtmlHelp_Click`), краткая справка (`HelpWindow`) осталась отдельным пунктом и получила кнопку открытия HTML | IO_PJT/Help/manual.html, IO_PJT.csproj, Services/HelpService.cs, Views/MainWindow.xaml(.cs), Views/HelpWindow.xaml(.cs), Test50 |
| **F154** | генерация POU по перечню тех.объектов выдаёт ПОЛНЫЙ формат выгрузки SCADA (`BufScadaPOUS`): новый `Services/ScadaPouFileBuilder.cs` — шапка `Common` (VER/Project/isCut/isFFB/ControllerTypeName/ControllerID/ResuorceID), `OnePOU` (ID/NAME/isFBD/GroupID/Enabled/POUNum/Disc + `PARAMS` DPARAMS=3/размеры/FONCOLOR/PRINTPAGEA4), блоки (`Info` = Марка+`ISAOBJ/PREFIX`, `IsaObjId`=`OBJMSID`, `cardId`, `IV`=`INITIALVALUE`, порядок по убыванию `GROBJTYPE`; имена встроенных операций по `IsaObjId`), `<Gotos/>`, `Links` (Negative/asPointer/UserEdit/Color/GetBitNum=`[BN]`/ConvertTo=`[CT]`, концы `FP`/`LP` пересчитаны на новые `T11ID`), `GrObj/OnePrim`, `ISAOBJSINFO`, `ISACARDSINFO` (Info = Марка+PREFIX, Name = NAME строки + `ISAOBJ/DISC`, KLPath с разделителем 0x08 без корня «[ВСЕ]», IsRetain=-1, SSize) и `COLORSTYLES`; ID — из настроек `Pou.*` в `SCADA_TEHOBJ_SETTINGS` (`ScadaPouObjectService.LoadGenSettings/SaveGenSettings`, вкладка «Параметры POU (F154)»); 0x08 в KLPath пишется плейсхолдером (в XML недопустим), файл — UTF-8 с BOM; `ScadaLibraryIsa.Disc` читает `ISAOBJ/DISC`; предпросмотр F128/F136 и генерация используют один сборщик, после записи — аудит карточек F143. Сверено с эталоном `_2622_PM_7001A.xml` (17 блоков/16 связей/3 подписи/11 карточек). Test 51. |
| **F154.1** | окно «POU по тех.объектам» падало на вкладках «Структура схемы» / «Связи» (`A TwoWay or OneWayToSource binding cannot work on the read-only property "IsResolved"`): `DataGridCheckBoxColumn` «OK» привязана к вычисляемому `ScadaSchemeEdge.IsResolved` односторонне (`Mode=OneWay`); сканер разметки теста 51 требует `Mode=OneWay` у любой чекбокс-колонки, привязанной к read-only предикату (`IsResolved`/`HasMissingEnd`/`IsConnection`/`IsFunctional`/`IsBindable`/`IsChannel`/`HasVarToken`). Test 51. |
| **F155** | несколько марок одного шаблона в одном POU: `ScadaPouGenSettings.InstancesPerPou` (1…64, ключи `Pou.*`), `ScadaPouFileGroup.PouChunks/PouCountOf` (нарезка и `PouCount` по N, пагинация `PouPerFile` — по POU), `BuildOnePou` собирает N экземпляров — `InstanceBox` (габарит по примитивам), `InstanceOffset` (Вертикально/Горизонтально/Сетка, зазоры `InstanceGapX/Y`), `OffsetPointList` (сдвиг `[PL]` с сохранением «*»), сквозные `T11ID`/карточки (`cardSlot`) и карточки своего экземпляра, `PageSize`/`LayoutNeed` (авто-рост `PARAMS/@WIDTH,@HEIGHT`, предупреждение при выключенном `AutoGrowPage`); имя POU — новый `Services/ScadaPouNameRules.cs` (токены `{Марка}`/`{Марки}`/`{МаркаN}`/`{Шаблон}`/`{Тип}`/`{Контроллер}`/`{Кол}`/`{№}`/`{Файл}`, неизвестный токен — предупреждение, дубль имени — `_2`); UI — блок «Раскладка экземпляров и имя POU (F155)» на вкладке «Параметры POU (F154)» (`PouInstancesPerPou`, `PouInstanceLayout`, `PouInstanceColumns`, `PouInstanceGapX/Y`, `PouAutoGrowPage`, `PouNameTemplate`); режим 1 (по умолчанию) не меняет выдачу F154. Test 52. |
| **F155.1** | `COLORSTYLES` (15+ записей, ≈1 КБ) не сохранялся, имена цветов приходили испорченными (`N?_TenixClosedWindow` вместо `№_TenixClosedWindow`): `[Value]` таблицы `SCADA_TEHOBJ_SETTINGS` была `TEXT(255)` — `SaveGenSettings` падал целиком («The field is too small to accept the amount of data…»), параметры POU не записывались. Исправление: `[Value] MEMO` в `Schema.CreateScadaSettingsTable` + миграция `ALTER TABLE … ALTER COLUMN [Value] MEMO` в `EnsureServiceTables` (идемпотентно, сбой не мешает открытию), `TableCreator.GetColumnLengths/GetColumnLength` (одно чтение схемы вместо соединения на колонку), описание таблицы в Access; тест 52 — сохранение/чтение 1022 символов с «№», попадание всех 15 стилей в POU, миграция базы «до 1.67»; в тесте 51 исправлено имя `№_TenixClosedWindow`. Test 52. |
| **F156.1/F156.2** | подписи, лежащие ВНУТРИ блоков (легенда входов `FCOM16`/`FCOM8`, в библиотеке 223 подписи в 31 шаблоне), на POU не читаются: порядок отрисовки в шаблоне задаёт `MSORT` (подпись 35 / блок 33), а в формате POU полей слоя нет (`Block` — 3 атрибута, `OnePrim` — 13, `GRNUM` везде 0), и блоки (FBD) SCADA рисует поверх `GrObj`. `ScadaPouFileBuilder.CoveredLabels`/`ScadaPouCoveredLabel` — перекрытие подписи блоком ≥60 % площади + предупреждение в отчёте («перекрыта блоком FCOM16 … текст читаться не будет»); «на первый план» без переноса координат: перекрытые подписи пишутся ПОСЛЕДНИМИ в `GrObj`, а флажок «Текст подписей из-под блоков — в блок» (`ScadaPouGenSettings.CoveredLabelsInBlock`, ключ `Pou.CoveredLabelsInBlock`, 28-й) дописывает текст в `Block/Params/@T11Text` (FBD-слой). Test 53. |
| **F156** | палитра цветовых стилей в сгенерированном POU. Цвет подписи в шаблонах — не цвет, а ссылка на стиль проекта: `PENCOLOR`/`BRUSHCOLOR` = `0x20000000 \| (ID − 1)` (536871071 → 160, 536870939 → 28, 536871086 → 175), `536870911` — «цвета нет»; без раздела `COLORSTYLES` SCADA писала «Ошибка определения BrushColor … не найден раздел: "COLORSTYLES"» и красила подпись красным. `Models/ScadaLibrary.cs` — `ScadaLibraryColorStyle` (Id/Name/Color) + `ScadaLibraryCatalog.ColorStyles/ColorStylesText/ColorStyleCount/FindColorStyle`; `ScadaLibraryService.Load` читает `COLORSTYLES` (реальная «Библиотека.xml» — 31 запись, ID 35 `я_TenixClosedWindow`, ID 162 `я_Красный`), без раздела — предупреждение. `ScadaPouFileBuilder` — `ColorStyleRefBase`/`NoColorValue`/`ColorStyleIdOf`/`ParseColorStyles`/`MergeColorStyles` (поле настроек → палитра библиотеки, по ID)/`FormatColorStyles`/`ColorStyleRefs`/`ColorStylesStatus`/`DefaultColorStyles` (`ID 160` белый 16777215, имя — полное проектное, см. F158 — дописывается только при реальной ссылке); `BuildColorStyles` пишет раздел всегда при непустой палитре сразу после `POUS` и предупреждает о неразрешённых ссылках (ID + подпись), `BuildDocument` получает каталог и шаблоны файла. Окно — кнопка «Взять стили из библиотеки» (`TakeColorStylesCommand`) и строка `PouColorStylesStatus`. Правило `ID = индекс + 1` подтверждено выгрузкой `Work\_Шаблоны\242134234234.xml` (155→156, 27→28, 174→175). Test 53. |
| **F157** | параметры POU по шаблонам: глобальные «Марок на POU», шаблон имени, раскладка, страница, «POU в файле», подписи и базы ID переопределяются для отдельного шаблона библиотеки. Хранение — таблица `SCADA_POU_TEMPLATE_SETTINGS` (ключ `TemplateKey` = «Тип\|ID», 17 колонок; **пустое значение = наследовать** общую настройку `Pou.*` из `SCADA_TEHOBJ_SETTINGS`, набор общих ключей — 28). `Models/ScadaPouTemplateSettings.cs` — строковые поля 1:1 с колонками, `IsOverridden`/`OverrideMark`/`OverrideSummary`, `EffectiveInstancesPerPou`, `PouCountText`/`GlobalPouCountText`, `Validate()`, `IsSelected`; сервис — `LoadTemplateSettings`/`SaveTemplateSettings` (полная замена, строки без переопределений не пишутся)/`DeleteTemplateSettings`/`EffectiveSettings(global, template)` (копия общих + `ApplyTemplateSettings`, N зажимается 1…64)/`ByTemplateKey`/`TemplateSettingKeys`. План: `BuildPlan(..., IReadOnlyDictionary<string, ScadaPouTemplateSettings>? templateSettings)` пишет в `ScadaPouFileGroup.Settings` эффективные настройки, `InstancesPerPou` группы и считает `PouCount` по ним; `ScadaPouGenResult.InstancesSummary` = «марки в POU — по шаблонам (1…4)». Сборка: `ScadaPouFileBuilder.Build`/`BuildPou` берут настройки группы (`GroupSettings`) — на каждый шаблон свои N, имя, страница, `PouPerFile`, подписи, ID; без строк в таблице вывод идентичен 1.69. Окно: вкладка «Параметры по шаблонам (F157)» — грид (☑, Тип, Шаблон, ID, Марок, POU, Общие, Свои) и форма выбранного шаблона с кнопками «↺» (`ClearTemplateFieldCommand`), массовые операции (отметки, «Копировать в отмеченные», «Сбросить к общим»), фильтр/поиск, сводка и пример имени POU; предпросмотр и генерация передают переопределения. Test 54. |
| **F158** | имя дописываемого цветового стиля. В F156 отсутствующий в выгрузках библиотеки, но используемый шаблоном стиль ID 160 (подпись `DVG0033` «Стат. бит 9…») писался с ВЫДУМАННЫМ именем «я_Белый», из-за чего при импорте POU SCADA создавала в проекте НОВЫЙ цветовой стиль вместо ссылки на существующий. Теперь имя — полное проектное: `ScadaPouFileBuilder.DefaultColorStyleName` = `№_TenixClosedWindow` (полное проектное имя; F160 — символ «» U+2116), `DefaultColorStyles` собирается из него (`<rec ID="160" Name="№_TenixClosedWindow" Color="16777215"/>`), цвет по-прежнему белый 16777215; запись по-прежнему добавляется только при реальной ссылке шаблона и отсутствии ID 160 в поле настроек/палитре библиотеки; `ColorStylesStatus` показывает имя в части «дополнено» (`дополнено: ID 160 «№_TenixClosedWindow» (цвет 16777215)`), поэтому в окне и отчёте видно, что ушло в файл. Переопределяется своей записью в поле «Цветовые стили» (поле приоритетнее библиотеки и дополнения). Test 53 (разбор записи, собранный POU, реальная библиотека + `DVG0033`), тесты 51/52 (ожидания палитры). |
| **F159** | слой графики POU: рамки и линии — не блоки FBD. `ScadaPouFileBuilder.BuildOnePou` писал в `<Block>` всё, кроме связей (20/21) и подписей (1), — включая рамки (`GROBJTYPE 2`) и линии (`7`); блоки шли по убыванию кода объекта (рамка — последней), а слой FBD в SCADA рисуется поверх графики `GrObj` → после импорта рамка/линия закрывала текст подписей. В выгрузке экземпляра SCADA рамка — это `<OnePrim OBJTYPE="2">` (`Work\_Шаблоны\242134234234.xml`), сборщик F144 (`ScadaLibraryService.BuildOnePouElement`) всегда делил верно. Теперь `IsFbdBlock` (31/34/35/36/37) определяет блоки, прочие не-связи/не-подписи (`shapePrims`) пишутся `GrObj/OnePrim` через `BuildPrim` (`OBJTYPE` = `GROBJTYPE`, координаты/размер/`DRAWTYPE`/цвета/`PARAMS` включая `[PL]` как есть); порядок `GrObj`: графика → подписи → перекрытые подписи (F156.2); ID: блоки → резерв связей → графика → подписи; графика пишется и при `IncludeLabels=false`; `CoveredLabels` считает перекрытием только блоки FBD; предупреждение «рамки/линии шаблона (N шт.) перенесены в графику POU»; `ScadaPouBuildOutput.ShapeCount` и сводка «подписей N, из них графики K». В библиотеке 20 из 234 шаблонов с рамками/линиями (18 рамок + 15 линий). Test 55. |
| **F160** | имя дописываемого стиля ID 160 — символ «№». В F158 имя было взято из испорченной кодировки: `N?_TenixClosedWindow` вместо `№_TenixClosedWindow` (та же порча «№», из-за которой F155.1 терял COLORSTYLES), поэтому SCADA по имени снова не находила стиль проекта и создавала новый. Теперь `ScadaPouFileBuilder.DefaultColorStyleName` = `№_TenixClosedWindow` (U+2116, UTF-8 `E2 84 96`), `DefaultColorStyles` = `<rec ID="160" Name="№_TenixClosedWindow" Color="16777215"/>`; обновлены `ScadaLibraryColorStyle.Display`, строка состояния `ColorStylesStatus`, руководство и ТЗ/AI_SPEC; поле «Цветовые стили» по-прежнему приоритетнее. Test 56 (константа, палитра, строка состояния, обратный разбор, POU: имя с «№», байты `E2 84 96`, нет «N?», версия 1.73); Test 53 — ожидания имени обновлены. |
| **F161** | текст подписи, перекрытой блоком, — только в БЕЗОПАСНЫЙ блок. Легенда внутри прямоугольника FBD-блока в POU не видна (слой FBD выше `GrObj`; `MSORT` шаблона в файл не переносится), поэтому F156.2 писала её текст в `Params/@T11Text` блока — но тег карточки в SCADA = `UPPER(card.Info) + T11Text` (F109), значит для блока С КАРТОЧКОЙ (FCOM16 `DVG0033`, `cardId` 900008…) перенос менял имя тега. Правило собрано в `ScadaPouFileBuilder.CoveredLabelAction(settings, blockHasCard)` → enum `ScadaPouCoveredLabelAction` (`LabelsOff` → `Dropped` → `SkippedOption` → `SkippedCard` → `InBlock`) и в текст предупреждения `CoveredLabelActionName` (одна функция для сборки и журнала). Новые настройки `ScadaPouGenSettings.CoveredLabelsInCardBlocks` и `DropCoveredLabels` (ключи `Pou.*`, всего 30), они же переопределяются по шаблону (`SCADA_POU_TEMPLATE_SETTINGS`: 2 колонки, `TemplateSettingKeys` = 19, ALTER-миграция баз 1.70–1.73 в `TableCreator`); `BuildOnePou` считает `blockCardIds` (ID блока → `CARDID` шаблона), при `DropCoveredLabels` перекрытые подписи исключаются из `labelPrims`; счётчики `CoveredLabelCount`/`CoveredTextCount`/`CoveredDroppedCount`. Окно: галочки «…и в блоки с карточкой» / «Не выводить перекрытые подписи» (вкладка F154) и поля «в блок с карточкой»/«не выводить» в «Параметры по шаблонам» (F157). Test 57; Test 53 — ожидания F156.2 обновлены; Tests 52/54 — 30/19 ключей; 40–56 — версия 1.74. |
| **F163** | второй вид выдачи генератора — «код для вставки в POU» (`.txt` в формате копирования схемы SCADA). Импорт POU-файла порядок слоёв не передаёт (F161.1: `<Blocks>` рисуется поверх `<GrObj>`, `MSORT` в выгрузку не попадает), поэтому подпись внутри блока FBD после импорта не читается — ручная вставка это обходит. Кнопка окна «Код для вставки в POU (.txt)…» (`ScadaPouGenerationViewModel.GenerateClipboardCommand` → `GenerateClipboardFiles`) делает тот же `BuildPlan` → `ScadaPouFileBuilder.Build` (режим, настройки F154–F161, переопределения F157), но вместо `.xml` пишет по файлу на КАЖДЫЙ POU: `ScadaPouFileBuilder.WriteClipboardFiles(dir, ClipboardPous)` (UTF-8 без BOM) + оглавление `_index.txt`. Формат снят с выгрузки заказчика `…DVG0033_1.txt` (те же 136 блоков / 128 связей / 24 `OnePrim`): `AGRAPH>>` + декларация + `<BufScada>`, `Common` с `PageMode="4"` и `PageID` = `OnePOU/@ID`, без обёртки `POUS/OnePOU/PARAMS`, порядок `Common → ISAGraf (Blocks/Gotos/Links) → GrObj → COLORSTYLES → ISAOBJSINFO → ISACARDSINFO`, отступы 2/4/6/8/10, только CRLF, реальный `0x08` в `KLPath`; **F163.1:** цвета объектов — ЛИТЕРАЛАМИ из палитры (`ResolveColorStyleRefs`), а раздел `COLORSTYLES` ПУСТ: при вставке из буфера SCADA стили по имени не сопоставляет и новых не создаёт, а ищет ID в палитре ПРОЕКТА, где нумерация другая (библиотека `TACSfbl`: стиль «№_TenixClosedWindow» — ID 160, `BrushColor=\"536871071\"`; проект заказчика — ID 180, `BrushColor=\"536871091\"`), поэтому даже полная палитра в кадре давала «Ошибка определения BrushColor. Имя стиля не определено»; в `.xml` ссылки на стили остаются (импорт разрешает по имени, F158/F160). `ISAOBJSINFO`/`ISACARDSINFO` — только свои для этого POU. `ScadaPouClipboardPou` (`PouName`/`FileName`/`FileSeq`/`PouIndex`/`PageId`/`Text`/счётчики/`Summary`), `ScadaPouBuildOutput.ClipboardPous`; имя файла — `ClipboardFileName` (база группы + номер `.xml`-файла + номер POU двумя знаками + имя POU по правилу F37); `FormatClipboardText` (`XmlWriter`: `Indent` 2, `NewLineHandling.None`, CRLF, без BOM/плейсхолдера); палитра `BuildColorStyles` считается один раз в `Build` и передаётся и в `BuildDocument`, и в коды вставки. **F163.2 (кодировка):** кириллица в `.txt` пишется в ANSI-совместимом виде — `ScadaPouFileBuilder.ToClipboardAnsi` = `CP1251.GetString(UTF8.GetBytes(s))` (константа `ClipboardAnsiCodePage` = 1251), обратное — `FromClipboardAnsi`; редактор SCADA при вставке читает буфер как ANSI и разбирает байты как UTF-8, поэтому корректный текст превращался в `DVG_v2.????. ??? 9 - ???????;` (латиница и рамки целы), а образец заказчика записан именно так («Стат» → `РЎС‚Р°С‚`); `.xml` и `_index.txt` — обычный UTF-8, символ вне cp1251 даёт предупреждение. Test 58 (формат, отсутствие `POUS/OnePOU`, совпадение блоков/связей/графики с `.xml`, «только используемое», пагинация, запись `.txt`, round-trip ANSI, сверка с образцом, версия 1.75). | Services/ScadaPouFileBuilder.cs, ViewModels/ScadaPouGenerationViewModel.cs, Views/ScadaPouGenerationWindow.xaml, Test58 |
| **F164** | **Шкалы и уставки в XML тех. объектов (v1.76).** Меню SCADA → «Обновление шкал и уставок (XML тех. объектов)…», окно `ScadaObjParamsWindow` + `ScadaObjParamsViewModel`. Значения в выгрузке — не в `PARAMS` (это паспорт канала: `S0` низ шкалы, `S100` верх, `M` точность, `KA`/`KB` множитель/база, `ED_IZM`), а в упакованном `IsaCard/@INITIALVALUE` (через запятую, по порядку полей типа блока; `N(v)` — повтор, `(a,b)` — структура). `ScadaIsaInitCodec.ScadaIsaInitValue` — парсер/сборщик: `FieldCount`, `GetRaw(index)`, `TrySetRaw(index, text)` (правка внутри повтора разворачивает только его; запись внутрь структуры запрещена с объяснением; упаковка повторов только для изменённого значения; `Render()` без правок = исходная строка). `ScadaIsaTypeCatalog` — «тип → позиции»: импорт `TACSfbl_all_*.txt` (CP1251, `[structure]`/`[field]`, `[functionBlock]`/`[pOUParam]`), встроенный сид `AD3_v2` (35) и `ADR_v3` (27 = 21 + 3×`T_out` по 2), кэш `SCADA_ISA_TYPES` (Kind S/T). `ScadaTechObjectParamService` (partial: движок, store, rules): объект ↔ точка IO_LIST по Марке (`Tag` → `MakeMarka`, `M_Marka`, `KKS`; «Точно»/«Без «_»»/маска `MaskPattern` с `{Marka}`), правила по шаблону (`TEMPLATENAME`/`*`) с галочкой `Enabled` у каждого параметра, цели `Isa:Поле` / `PARAM:Атрибут` / `Calc:Gis|Wsig`, источники `IO_LIST` / `Литерал` (`{Колонка}`, `{Marka}`) / `По умолчанию` / `Вычисление` / `Не менять`. `ScadaObjParamResolver.TryNormalizeValue` — формат как в IO LIST (`0,00`→`0.00`, знаки сохраняются, REAL без дроби → `.0`, DINT без `.0`, BOOL/TIME/DATE). Умолчания профиля: низ/верх шкалы, уставки. `_SP_HH`/`_SP_LL`/`_HLB.*` не обновляются; `Gis` — значение из настроек (иначе «вычисление не задано»), `Wsig` — авто по включённым уставкам (F164.1). Запись `ScadaTechObjectXmlWriter` — только текст значения атрибута со сверкой старого значения (структура/отступы/порядок/BOM сохраняются), выход по умолчанию `<имя>_params.xml`. Хранение: `SCADA_TEHOBJ_PARAM_RULES` (Profile/Template/Param/Target/Source/Field/Literal MEMO/DefaultValue/Enabled/Priority/Note) и строка `ObjParam.Settings` в `SCADA_TEHOBJ_SETTINGS` (MEMO «Ключ=Значение», профили F57). Отчёт Excel (марка/шаблон/тип/параметр/куда/было/стало/состояние). **F164.1:** обозначения полей AD3_v2 закреплены в сиде каталога (`ShortName`: Вх/Ст/Нниз/Нврх/ШкН/АН/ПАН/ПН/ПВ/ПАВ/АВ/ШкВ/Гис/Тф/Кор/Сигн/Комп/Квит/Wсиг); `Wsig` (USINT) собирается `BuildWsigMask` — биты 0…5 (An/PAn/Pn/Pv/PAv/Av) по включённым правилам уставок (51), бит 6 — `WsigRateControl` (115), явный `WsigMask` важнее, авто off + пустая маска → «вычисление не задано»; цели `Calc:Gis`/`Calc:Wsig` пишутся в одноимённые поля ISA. Тест 59. |
| **F165** | **Объединение разных шаблонов одного классификатора на одном POU (v1.77).** Один объект классификатора описан несколькими строками TEHOBJ с РАЗНЫМИ шаблонами (`1120-PZIA-22104` = `ADR` + `AD3` + `HLB`, `…_main`, `…_reserve`) — раньше получалось 3–5 отдельных POU. Правила — вкладка «Объединение на одном POU (F165)», ключ `Pou.MergeRules` в `SCADA_TEHOBJ_SETTINGS` (MEMO), строка `Классификатор|1|Горизонтально|DISC|main;reserve|0`: классификатор = последний сегмент USERGROUP (`SAI1000-01R`; маски `*`/`?`, подстрока), «Объединять», раскладка, признак объединения (`DISC` по умолчанию; `NAME`/`MARKA`/`KKS`/`OBJDPARAM`), порядок (подстроки марок через `;`), «Объектов в POU» (0 — все). Модель `Models/ScadaPouMergeRule.cs`: `ClassifierOf`/`ClassifierPathOf`/`Matches`/`MaskMatch`/`KeyOf`/`OrderIndexOf` (`NoOrder`)/`Validate`/`ToSettingText`/`TryParse`/`ParseList`/`SerializeAll`/`Find`; пустое значение признака не объединяется; одно правило на классификатор. План: `ScadaPouObjectService.BuildPlan` собирает merged-группу (`ScadaPouFileGroup.IsMerged`, `MergeRule`, `Classifier`, `TemplateKey=merge:<классификатор>`, `Settings` = общие `Pou.*` + раскладка правила), `ScadaPouEntry` — `MergeKey`/`Classifier`/`RowIndex`/`OrderIndex`, сортировка ключ → позиция правила → строка, нарезка `MergeChunks` по ключу (не по «марок на POU»), `PouCountOfGroup`, `MergedPouCount`/`RowsMerged`/`MergeSummary`; имя файла `Контроллер_Объединенные_<Классификатор>_N.xml`; предупреждения — пустой признак, ключ из одной строки, правило без строк; легаси `BuildFiles` merged-группы пропускает. Сборка: POU из СЕГМЕНТОВ — `PouParts`/`BuildPouParts` (кэш блоков/графики/подписей/связей/состава/перекрытых подписей на шаблон), `LayoutInstances` (курсор по фактическим габаритам; совпадает с `InstanceOffset` для одинаковых шаблонов), `PageSizeOfInstances`/`LayoutNeedInstances`, предупреждения по каждому шаблону, «объединены объекты N шаблонов», «карточек больше шага ID»; имя POU по умолчанию — ключ объединения, токены `{Ключ}`/`{Классификатор}` в `ScadaPouNameRules`; коды вставки F163 — по тем же POU. Окно: грид правил и кнопки «Добавить правило»/«Удалить»/«Собрать из перечня»/«Сохранить параметры POU», сводка/подсказка; VM — `MergeRules`/`SelectedMergeRule`/`AddMergeRuleCommand`/`RemoveMergeRuleCommand`/`FillMergeRulesCommand`/`RefreshMergeRulesCounters`/`LoadMergeRules`. Test 60 (правила, план, сборка, раскладка, порядок, ключи/пагинация, `.txt`, БД, UI/документация); Tests 52/54 — ключей `Pou.*` 31; 40–59 — версия 1.77. |













## 10. Смоук-тесты: устройство и добавление нового

### 10.1 Устройство

- Проект `IO_PJT.Smoke` — консольный, ссылка на `IO_PJT`; **partial-класс `IO_PJT.Smoke.Program`** разбит на файлы по тестам (см. §3).
- `Program.cs`: `Check(cond, name)` (счётчики OK/FAIL), `Log`, `RunTest(title, body)` (исключение = FAIL теста, остальные работают), `Main` регистрирует тесты и печатает `ИТОГО: OK N, FAIL M`; код выхода 0/1.
- Помощники: `NewDbPath()` (%TEMP% `iosmoke_<guid>.accdb`), `DeleteDb` (GC.Collect перед удалением — иначе lock ACE), `CreateDb(path)` (служебные + IO_LIST + MODBUS_MAP), `MakePoint(tag, ioType, service)`.
- Внешние файлы НЕ нужны: xlsx генерируется через ClosedXML в коде (`Gen.Common.cs`), шаблоны — встроенные строки или ресурсы теста.

### 10.2 Как добавить тест (пошагово)

1. Создать файл `IO_PJT.Smoke\TestNN.<Тема>.cs` с `public static partial class Program` и методом `private static void TestNN_Name()`.
2. Внутри — `Check(...)` на каждую проверку (имя — по-русски, суть проверки в имени).
3. Зарегистрировать строку `RunTest("NN. <Название>", TestNN_Name);` в `Main` (Program.cs).
4. Собрать решение, запустить DLL напрямую (§2), убедиться: `ИТОГО: OK <старое+new>, FAIL 0`.
5. Если функция регрессионная — добавить сценарий «до/после» (вкл/выкл) как в Test11.

### 10.3 Текущий набор (47 тестов, 1187 проверок)

1. Схема БД и реестр колонок · 2. IO_LIST upsert+аудит · 3. Импорт MODBUS_MAP · 4. Маски · 5. Связывание и адресация · 6. План блоков · 7. Генерация XML · 8. Объекты мастер-шаблона · 9. Реальный шаблон `ModbusTCP_reserv_v0.xml` · 10/10.1. Баг `.Busy` · 11. F105/F110/F112 · 12. F106 (точка в именах) · 13. F108 (шаблоны только из БД, без внешних путей) · 14. F113 (M_Bit из совмещённого M_Address) · 15. F115 (master-объекты в логических шаблонах) · 16. F116 (шаблоны Typno при «Сохранить настройки») · 17. F117 (описания таблиц/полей Access) · 34. F136 (порты/шрифт POU) · 35. F137 (предпросмотр POU по строке) · 36. F138 (перенос в IO_LIST_DEL) · 37. F139 (идентичность документа) · 38. F140 (архив IO_LIST_DEL и восстановление) · 39. F141 (поля аудита импорта) · 40. F142 (библиотека типов SCADA) · 41. F143 (привязка карточек мастеров) · 42. F144 (объекты шаблонов и генерация POU) · 43. F145 (`{M_BusBlock}` из плана) · 44. F146 (выгрузка аудита в Excel по полям) · 45. F147 (переименование тегов при импорте) · 46. F148 (перечень тех.объектов в `.xls` 97-2003 и выбор листа по шапке) · 47. F149 (замена шаблона при импорте: вопрос, сквозная ревизия, очистка маппинга, разделители окна).

## 11. Карта документации (что где читать)

| Файл | Что содержит | Когда читать |
|---|---|---|
| `IO_PJT\AI_SPEC.md` (этот) | архитектура, правила, ловушки, чек-листы | перед первой задачей; при сомнениях в процессах |
| `Work\ТЗ.md` (корень репо: `Work\Work\ТЗ.md`) | **утверждённое ТЗ рев.13**: поведение всего функционала, перечень изменений, приёмка | когда нужно точное поведение (что именно должен делать функционал) |
| `IO_PJT\IOclass.md` | дерево IOPoint, DDL всех таблиц, правила записи Excel, **журнал фич F34–F117** | при работе с моделью/колонками/DDL; при поиске «что уже делали в Fxx» |
| `IO_PJT\SCADA_XML_STRUCTURE.md` | полная расшифровка XML SCADA (BufScada, BufScadaPOUS, TEHOBJ), примеры | при любой работе с генераторами XML |
| `IO_PJT\Генерация технологических объектов Modbus.md` | колонки листа TEHOBJ, маппинг типов | задачи по F12 |
| `IO_PJT\Modbus RTU_TCP block.md` | заметки по блокам опроса | задачи по плану пакетов |
| `IO_PJT\IOLISTtoDB_v0.MD` | архив v0 (не использовать как источник истины) | только исторически |
| `IO_PJT\_Specification\*` | исходные задания заказчика, скриншоты, примеры xlsx | уточнение требований |
| XML-комментарии в коде | пояснения F-метками (`/// <summary>F105: …`) | при чтении конкретных методов |

Правило: **источник истины по поведению — ТЗ.md, по структуре данных — IOclass.md, по формату файлов — SCADA_XML_STRUCTURE.md.** Расхождения кода с ТЗ = баг (или ТЗ нужно ревизовать явно, добавив строку в «Перечень изменений»).

## 12. Ловушки среды и инструментов (чтобы не потратить часы)

1. **PowerShell и кириллица:** длинные команды (примерно >400–600 символов) с кириллицей «рвут» UTF-8 — теряются первые букв слов, кириллические имена файлов в путях ломаются (`Г` → пусто). Правила: команды держать короткими; пути с кириллицей подавать через `read_files`/`editor`, не через PowerShell; либо кодировать символы (`[char]0x432` и т.п.).
2. **Режим Plan** (без права правок) блокирует `Remove-Item`, `>`-редиректы и прочие state-changing команды. Рабочие паттерны: логи в `%TEMP%` через `Start-Process -RedirectStandardOutput` либо инструменты чтения/редактирования файлов.
3. **Лимит инструментов:** `editor` принимает ≤6000 символов на операцию — большие вставки разбивать на части (заменять хвостовую строку предыдущей части на «хвост + новый кусок»). `read_files` — до 2000 строк/47к символов за вызов, длинные файлы листать `start_line/end_line`.
4. **`search_codebase` не индексирует проект смоука** (`IO_PJT.Smoke`) — искать в нём через `Select-String`/`findstr`. По основному проекту — search_codebase удобен.
5. **Кэш и «старые копии»:** смоук запускать только от собранной DLL (§2); после правок — обязательно пересобрать решение, иначе тесты бегут на старом коде.
6. **`dotnet build` solutions:** `.sln` = `IO_PJT\IO_PJT.sln`. Сборка смоука включена в решение (Debug по умолчанию).
7. **Файлы данных в репозитории:** не удалять/не «чистить» `Work\Work\*` (xlsx/accdb/шаблоны) — это данные пользователя; в коммит их включать только по явной просьбе. Временные логи `_f99_*.log` — в `.gitignore`.
8. **Кодировка:** исходники UTF-8 (часто с BOM); при записи файлов сохранять кириллицу; НЕ пересохранять файлы в ANSI. XAML/строки с кириллицей не «экранировать».
9. **OleDb:** рабочий поток — один `using var cn/using var cmd`; повторы при блокировке (`DbProbe.IsLockError`, 3 попытки, `Thread.Sleep(300*attempt)`); `CommandTimeout = DbProbe.TimeoutSeconds`; параметры через `OleDbArgs` (защита от инъекций), LIKE-спецсимволы экранировать.
10. **Удаление объектов в XML-генераторах:** всегда проверять связность (Links FP/LP, примитивы, карточки) — половина исторических багов F-серии про «висячие» ссылки после удаления/переименования.
11. **git:** ветка `main`, origin `github.com/ahtoh80-hub/Work`. Коммиты — с осмысленным русским сообщением; push только после зелёного смоука и сборки Debug+Release.

## 13. Чек-лист новой фичи (проходить ПОСЛЕДОВАТЕЛЬНО)

0. **Понять требование.** Найти в `ТЗ.md`/`IOclass.md` описанные смежные механизмы; определить, какая F-метка будет у задачи (продолжить нумерацию: следующая после F117 — F118). Сформулировать: входные данные, поведение, что НЕ должно сломаться (регрессии).
1. **Прочитать целевые файлы целиком** (или значимые фрагменты) + их тесты в смоуке.
2. **Модель/настройки** (если нужна новая настройка): свойство INPC в класс настроек + `Clone()` → ключ в `SettingKeys` → ветка в `LoadSettings` → ветка в `SaveSettings` → default безопасный (false/прежнее значение).
3. **Бизнес-логика** в сервисе (sealed-класс, `using var` для OleDb, ретраи при блокировке, предупреждения — отдельным списком с дедупликацией, не `MessageBox`).
4. **UI:** XAML (+1 RowDefinition при добавлении в сетку F13), привязка TwoWay, тултип по-русски; команды/свойства в VM через `Set(ref…)`/`RelayCommand`.
5. **Обратные пути:** сохранение настроек, превью, «Проверить шаблон» — обновить, если логика их затрагивает.
6. **Смоук:** новый `TestNN` (или расширение существующего) с регрессионными ветками (default вкл/выкл), регистрация в `Main`.
7. **Документация (обязательно):**
   - `IOclass.md` — новый раздел `### Fxxx — <суть> (дата)` в конце журнала (стиль предыдущих записей: что, где, как, итог смоука);
   - `Work\Work\ТЗ.md` — строка в «Перечень изменений» (ревизия +1) + правка описания в соответствующем §;
   - `AppInfo.cs` — `Version` при пользовательской заметной функции (X.Y);
   - XML-комментарии `/// <summary>Fxxx: …` у изменённых методов.
8. **Сборка:** Debug и Release — **0 ошибок** (предупреждения, появившиеся от ваших правок, убрать; старые CS8600 не трогать без нужды).
9. **Прогон смоука:** `ИТОГО: OK <выросло>, FAIL 0`.
10. **Коммит и push:** `git add -- <только изменённые файлы>` (не захватить данные пользователя), сообщение по-русски вида `Fxxx: суть`, затем `git push origin main`. Отчитаться: что сделано, версия, счётчик смоука.

## 14. Приёмка (Definition of Done)

- [ ] Сборки Debug + Release — 0 ошибок.
- [ ] Смоук — 0 FAIL, счётчик вырос (новые проверки добавлены).
- [ ] Default-поведение не изменилось (новые флаги = false / эквивалент старого пути).
- [ ] Нет «висячих» ссылок в XML (если менялась генерация): T11ID/cardId уникальны, FP/LP ссылаются на существующие блоки.
- [ ] Настройки: ключ + Load + Save + Clone + roundtrip-тест.
- [ ] Документация обновлена (IOclass.md, ТЗ.md ревизия, AppInfo при необходимости).
- [ ] Кириллица в новых строках не повреждена (проверить глазами/чтением файла).
- [ ] В коммит не попали посторонние файлы (данные, логи, bin/obj не вручную).
- [ ] Push выполнен; рабочее дерево чистое (`git status` без неожиданностей).

## 15. Рецепты типовых изменений (быстрые ответы «как»)

### 15.1 Добавить настройку генерации (галочка/число)

1. `Models/ModbusBlockPlan.cs` → `ScadaMbGenSettings`: свойство `{ get; set; }` через `Set(ref…)` + в `Clone()`.
2. `Services/ModbusBlockPlannerService.cs`: имя ключа в `SettingKeys` (~L687), чтение в `LoadSettings()` (после чтения словаря `values`, парсинг bool/числа с fallback на default), запись в `SaveSettings()`.
3. `Views/ScadaModbusBlocksWindow.xaml`: элемент в сетку (+1 `RowDefinition`), `Mode=TwoWay`, тултип.
4. Потребитель логики: ветка в генераторе (обычно `ScadaDataOutXmlService`/`ScadaTemplateXmlService`), **default = прежнее поведение**.
5. Тест: ветки выкл/вкл + roundtrip Save/Load в смоуке.

### 15.2 Добавить колонку в служебную таблицу

1. `Data/Schema.cs`: колонка в DDL-константу таблицы.
2. `Services/TableCreator.cs` → `EnsureServiceTables`/`EnsureColumns`: `ALTER TABLE … ADD COLUMN` идемпотентно (проверка существования через схему OleDb).
3. Чтение/запись в сервисе таблицы; при добавлении в `SCADA_TEMPLATE_VARS` — не забыть грид VM (`LoadDataTemplateVars`/`SaveDataTemplateVars` или `…MasterObjectVars`).
4. Тест: создание свежей БД + повторный прогон (идемпотентность).

### 15.3 Добавить предупреждение генерации (код Fxxx)

- Формировать строку вида `Fxxx: <суть> (<объект>)`, добавлять в общий список предупреждений с **дедупликацией** (HashSet по «пакет+объект»), отдавать в UI-панель; критичные ошибки — отдельно (`Errors`), не смешивать.
- Примеры: «F105: удалён непривязанный битовый объект …».

### 15.4 Добавить смоук-тест

См. §10.2. Не создавать внешних файлов; данные — через ClosedXML/строки; БД — `%TEMP%`; после теста `DeleteDb`.

### 15.5 Изменить имя/машинную подстановку в XML

- Токены мастера: `SubstituteMasterTokens`/`ContainsMasterToken` (ScadaTemplateXmlService) — тест 10.1.
- Имя объекта data-цепочки: `TagNameFor` (F75, ведущий `_`), маппинги `SCADA_TEMPLATE_VARS`, `ApplyMasterObjectSuffix`/`SubstituteWithMasterMapping` (F101–F104).
- После правок — обязательно прогнать тесты 8, 9, 10, 10.1, 11.

### 15.6 Новое окно/меню

1. `Views/NewWindow.xaml(+.cs)`, VM в `ViewModels` (наследник `ViewModelBase`).
2. Пункт в `Views/MainWindow.xaml` (меню SCADA/Импорт) + обработчик в code-behind (открыть окно, передать `DbPath`/`AppServices`).
3. Сервис окна — свой экземпляр от текущего `DbPath` (как у F13).
4. Справка (`HelpWindow`) и «О программе» — при необходимости.

### 15.7 Регресс «раньше работало»

- Перед изменением найти в смоуке существующие проверки затрагиваемого поведения; сохранить их в прежнем виде.
- Добавить новую ветку **дополнительно**, не переписывая старую (пример: Test11 проверяет и default-ветку, и включённую настройку).

## 16. Case study: как решалась задача F105 (образец рассуждения)

Исходное требование заказчика: *«Настраиваемое удаление битовых объектов, которые остались без привязки. Битовые объекты, у которых марка не привязалась, по настройке должны удаляться из цепочки. По умолчанию — не удалять.»*

Как это разбирается (повторять такой порядок мышления):

1. **Найти место в коде.** «Битовые объекты» → поиск `Bit\d`/`M_Bit` → `ScadaDataOutXmlService.ApplyBindingSubstitutions` (там же F75/F96/F97). «Цепочка» → копирование data-шаблона в POU + Links + примитивы `[TEXT]` + карточка.
2. **Сформулировать условие удаления** (все конъюнкции): настройка вкл ∧ имя битовое ∧ битовая ветка активна (режим «Адрес» не трогаем) ∧ марка не нашлась (нет точки с `M_Bit` либо пустая `M_Marka`) ∧ нет явной строки маппинга (иначе пользователь явно что-то хотел).
3. **Выбирать механизм настройки:** настройка генерации → `ScadaMbGenSettings` + `SettingKeys` + Load/Save/Clone + чекбокс в сетке F13. Default = false = старое поведение (регрессия исключена по построению).
4. **Сохранить связность XML:** при удалении блока — `removedT11` → обрезка Links (FP/LP) и примитивов; карточку не создавать; предупреждение `F105: …` с дедупликацией.
5. **Расширить `bool`-контракт:** `ApplyBindingSubstitutions` → `bool` («клон добавлен»), call-site ветвится. Изменение сигнатуры — безопасно, потому что метод внутренний.
6. **Тест:** Test11 со всеми ветками (default / вкл / вкл+строка / вкл+режим «Адрес» / roundtrip настроек) — и регресс всех прежних тестов не тронут.
7. **Документы:** запись в конце `IOclass.md`, строка ревизии в `ТЗ.md`, `AppInfo.Version` 1.0 → 1.1, `/// F105` в коде.
8. **Приёмка:** Debug+Release 0 ошибок, смоук 120/0, коммит `F105: …`, push.

Такой же порядок — для любой новой задачи (§13).

## 17. Список окон и точек входа (ориентир по меню)

| Меню/кнопка | Окно | VM |
|---|---|---|
| Файл → Открыть базу… | встроенный диалог | MainViewModel |
| Импорт → Импорт IO LIST из Excel… / Modbus_MAP… | `ImportWindow` (одно окно, профиль) | `ImportViewModel` |
| Импорт → Обновление адресацию Modbus… | `ModbusAddressingWindow` | `ModbusAddressingViewModel` |
| Импорт → История изменений… | `HistoryWindow` | `HistoryViewModel` |
| SCADA → Генерация перечня Modbus (Тех.объекты)… | `ScadaTechObjectsWindow` | `ScadaTechObjectsViewModel` |
| SCADA → Генерация блоков Modbus (XML)… | **`ScadaModbusBlocksWindow` (F13)** | **`ScadaModbusBlocksViewModel`** |
| SCADA → Генерация экземпляров типовых алгоритмов… | `ScadaAlgoInstancesWindow` | `ScadaAlgoInstancesViewModel` |
| Таблица → создать/копия/очистить/обновить | встроенные диалоги | MainViewModel |
| Справка → Руководство / О программе | `HelpWindow` / диалог (`AppInfo.Version`) | — |

Карточка сигнала — `CardWindow`; редакторы XML-шаблонов — `TemplateCodeWindow` (единый флоу «файл → окно кода → сохранить в БД»).









