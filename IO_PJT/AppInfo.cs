namespace IO_PJT
{
    /// <summary>Program metadata (task 19.11.2026, item 6): current version is shown
    /// in the Help - About dialog.</summary>
    public static class AppInfo
    {
        /// <summary>Current program version. Versioning restarted at 1.0 (previously F-numbering,
        /// last F100); the change log lives in Work/ТЗ.md ("Перечень изменений").
        /// 1.1 = F105 unbound bit object removal (data templates) + F102/F103 master
        /// object name mapping fixes; smoke suite Test 11.
        /// 1.2 = F106: dot "." is a normal character in names/marks (never replaced
        /// with "_") + F13 window overlap fix (master objects group); smoke Test 12.
        /// 1.3 = F107: dataout template falls back to SCADA_DATAOUT_TEMPLATES when
        /// the configured file path is missing (DB moved to another computer);
        /// smoke Test 13.
        /// 1.4 = F108: templates live only in the DB/editor — file mode and all
        /// external path settings removed from F13 (no file paths in the DB);
        /// smoke Test 13 (templates from DB).
        /// 1.5 = F109: master object card carries the base name only (no member):
        /// SCADA composes the tag as UPPER(card.Info) + T11Text, so a card named
        /// with the full member name imported as "_X.BUSY.Busy"; master and its
        /// .Busy/.Error members now share one card (as in the SCADA template),
        /// F101 "ending" mapping syncs the member T11Text, TCP/RTU merge keeps
        /// the shared cardId; smoke Tests 8/9/10 extended (F109 invariants).
        /// 1.11 = F115: master-modbus objects are no longer mixed into logic data templates;
        /// stale F52 rows are filtered/removed; smoke 230 checks.
        /// 1.12 = F116: "Сохранить настройки" no longer loses Typno Template names when
        /// a dataout template is absent from SCADA_DATAOUT_TEMPLATES; referenced names
        /// stay in the Typno ComboBox list, Typno map is saved before template refresh;
        /// smoke Test 16 (234 checks).
        /// 1.13 = F117: Access table and field descriptions are filled on create/open
        /// (DAO Description) for IO_LIST, MODBUS_MAP and all service tables; smoke Test 17
        /// (242 checks).
        /// 1.14 = F119: XML template storage is chosen by body kind — logic (no
        /// .DataOut[/.DataIn[) lives ONLY in SCADA_ALGO_TEMPLATES, read in
        /// SCADA_DATAOUT_TEMPLATES, write in SCADA_DATAIN_TEMPLATES; ScadaTemplateStore
        /// routes/relocates/deletes, SCADA_ALGO_TEMPLATES got Version/SavedAt and
        /// file-name-only FilePath (no path binding, "Обновить из файла" removed),
        /// legacy logic is migrated from data tables on DB open; smoke Test 19
        /// (264 checks).
        /// 1.15 = F119.1: object mapping of logic templates has its own
        /// SCADA_TEMPLATE_VARS scope "logic" (was "dataout"); mapping rows are
        /// relocated when a template changes kind (logic <-> read <-> write), legacy
        /// rows are migrated on DB open, deletion cleans dataout/datain/logic rows;
        /// smoke Test 19 (269 checks).
        /// 1.16 = F119.2: "Сохранить настройки" no longer recreates a deleted
        /// template from the stale DataOutTemplateName/editor code (SCADA_MB_TEMPLATE
        /// "dataout") — existence is checked in the DB, the name is cleared with an
        /// explanatory status; deleting a template also clears the current name,
        /// the matching editor body and the persisted inline row (ForgetDeletedTemplate).
        /// smoke Test 19 (271 checks).
        /// 1.17 = F119.3: data/logic generation no longer stops when the main
        /// "шаблон привязок" is missing/deleted — PickDataTemplateContext falls back
        /// to the first valid named template (logic from SCADA_ALGO_TEMPLATES, then
        /// read from SCADA_DATAOUT_TEMPLATES), so data files are still produced by
        /// Typno rules; previously the gate silently switched to "простые привязки".
        /// smoke Test 19 (275 checks).
        /// 1.18 = F119.4: the data-templates status line (F98) now resolves template
        /// names in ALL storages — read (SCADA_DATAOUT_TEMPLATES), write
        /// (SCADA_DATAIN_TEMPLATES) and logic (SCADA_ALGO_TEMPLATES), so write
        /// rules (AOR16 -> MB_AO_WORD16K_RES etc.) no longer show a false
        /// "не найден" warning; the warning now lists all three tables.
        /// smoke Test 19 (277 checks).
        /// 1.19 = F119.5: logic templates explicitly mapped in SCADA_TYPNO_MAP are applied
        /// only by their own rules; only unmapped ("global") logic templates are added to
        /// every Typno (F112). Fixes overlay of MB_DI_TO_LOOP and MB_LOOP_TO_DO chains in
        /// every generated file; smoke Test 19 (279 checks).
        /// 1.20 = F119.6: STRICT Typno binding — a binding gets chains only from templates
        /// listed in the rules of its Typno; logic templates without a rule are NOT applied
        /// at all (legacy F112 "global logic" only remains for calls without typnoMap) and
        /// are reported in the status line ("логика без правила Typno"); Typno without any
        /// rule is skipped with warning F33. Verified by unique VALUE markers (object names
        /// in templates are arbitrary). smoke Test 19/11 (281 checks).
        /// 1.21 = F119.7: logic templates are generated BY IO_LIST RECORDS, not by Modbus
        /// address space: one chain per record with the Typno (address/М_PlcTag ignored),
        /// written to separate files per (Typno, logic template, controller, station);
        /// packet-based files now contain only read/write chains (ModbusOnlyTypnoMap).
        /// smoke Test 19 (284 checks).
        /// 1.22 = F119.8: template MODE column ("Адрес" / "Адрес/бит" / "Tagname") in
        /// SCADA_ALGO/DATAOUT/DATAIN_TEMPLATES; logic defaults to Tagname (record-based
        /// generation F119.7 enabled only for Tagname), data templates default to "Адрес".
        /// Mode is editable in the "Data-шаблоны" grid and saved immediately; new setting
        /// "LogicByControllerOnly" generates logic as one file per controller (mass mode).
        /// smoke Test 19 (289 checks).
        /// 1.23 = F119.9: template mode is reduced to "Адрес"/"Tagname" (no template-level
        /// "Адрес/бит"; legacy values are normalized on save/migration). Object mode
        /// ("Адрес"/"Адрес/бит" + bit number) remains only for data templates: a Tagname
        /// template shows object mode empty and disabled, mapping is saved without BitMode,
        /// auto defaults are not applied, and Tagname generation ignores F75/F80 bit binding
        /// (noBitBinding). smoke Test 19 (296 checks).
        /// 1.24 = F119.10: logic POU names no longer degenerate to the literal
        /// "MB_M_SlaveStation_data_Typno" — synthetic logic packets (F119.7) now carry
        /// the IO_LIST column values of the first record in the group (ColumnValues),
        /// so tokens {M_SlaveStation}/{Typno}/other {Column} in DataOutPouNamePattern
        /// resolve again (as they did in address-based generation); the group Typno is
        /// always authoritative for {Typno}. smoke Test 19 (298 checks).
        /// 1.25 = F120: "Эталон" (Disc key) in SCADA_TYPNO_MAP may be left EMPTY — the
        /// exemplar is then chosen by the signal type of each binding (M_DataType:
        /// BOOL/Bit → BOOL, Floating → REAL, 32-/64-Bit → DINT, otherwise INT), so
        /// rules created by "Заполнить из данных" (or added manually without a type)
        /// are no longer dropped on save and no longer give F33 "Typno не сопоставлен";
        /// F98 status marks such rules "(эталон по типу)". smoke Test 20 (304 checks).
        /// 1.26 = F120.1: in the "Тех.объекты" window the SCADA_TYPE_MAP save button moved
        /// from the top toolbar into the "Типы данных IO List → SCADA" group, next to
        /// "Добавить"/"Удалить", and is now labelled just "Сохранить" (same command
        /// SaveMappingsCommand, full replacement of SCADA_TYPE_MAP).
        /// 1.27 = F121: in SCADA_TYPE_MAP a row with EMPTY "Тип в IO List" (Source = null)
        /// defines the DEFAULT SCADA type: points whose M_DataType is not filled get that
        /// Target in the "Тех.объекты" list (MapDataType fallback; BuildRows). Such a row
        /// is kept by SaveTypeMappings (exactly one; rows without Target are dropped) and
        /// unmapped non-empty types still return the source type + UnmappedTypes. smoke
        /// Test 21 (312 checks).
        /// 1.28 = F121.1: fixed the "Типы данных IO List → SCADA" group layout — the added
        /// hint TextBlock made the non-docked DataGrid default to Dock=Left, so the table
        /// collapsed to ~0 width (only the buttons were visible). DockPanel now uses
        /// LastChildFill=False and the grid/TextBlock are docked Top, so SCADA_TYPE_MAP
        /// rows are shown again.
        /// 1.29 = F122: the "Станции slave (SCADA_MB_SLAVE_RULES)" toolbar got the missing
        /// "Удалить" button bound to the existing DeleteRuleCommand (it was available in the
        /// view model but not exposed in the window); removal is applied by "Сохранить
        /// правила SlaveId" like adding a station.
        /// 1.30 = F123: per-Typno master Modbus block template — SCADA_TYPNO_MAP got a
        /// MasterTemplate column (DDL + ALTER migration, grid column in the Typno rules).
        /// Packets of that Typno are generated with its template (WriteProtocolSplit takes
        /// templateByPacket); the Typno template wins over the station (F29) and protocol
        /// (TCP/RTU) fallbacks; a packet mixing Typno with different templates falls back
        /// with a warning, unknown template names warn too. smoke Test 22 (318 checks).
        /// 1.31 = F124: IO_LIST got M_Typno (DDL + DataColumns auto-ALTER; existing rows
        /// are filled from Typno on migration). Modbus generation (BuildPlan -> binding Typno,
        /// SCADA_TYPNO_MAP rules, "Заполнить из данных") now uses M_Typno; the Typno column is
        /// kept for future LOGIC generation (logic still reads Typno). Points without
        /// M_Typno are skipped in Modbus (SkippedNoTypno). smoke Test 23 (323 checks).
        /// 1.32 = F125: "Из файла…" for SCADA_MASTER_TEMPLATES adds the XML directly
        /// (no code editor, name = file name); TCP/RTU ComboBoxes removed — generation takes
        /// the first template of the needed protocol (ApplyDefaultMasterTemplateNames;
        /// Typno F123 / station F29 overrides still win). smoke Test 24 (326 checks).
        /// 1.33 = F126: "Построить превью" reports minimum data sufficiency when no packet
        /// is formed — MissingModbusFields lists empty required fields (M_PlcTag, M_Typno,
        /// M_FuncCode, M_Address, M_SlaveIdMain/IP) with counts; status shows them. smoke
        /// Test 25 (329 checks).
        /// 1.34 = F127: copy/paste of data-template object settings — right-click an object
        /// ("Копировать/Вставить свойство объекта") or a template in the list ("Копировать/
        /// Вставить свойства шаблона", matching object names only). Bit is copied only for
        /// mode "Адрес/бит"; Tagname targets skip mode/bit. smoke Test 26 (335 checks).
        /// 1.35 = F127.1: pasted object settings are visible immediately — IoColumn/Literal
        /// of MbDataTemplateVarRow are now INPC and the objects view is refreshed after paste.
        /// smoke Test 26 (336 checks).
        /// 1.36 = F128: right-click a data template or a master packet template ->
        /// "Предпросмотр POU…" opens a read-only window rendering the template POU: blocks
        /// (coords/names), links (PL) and [TEXT] captions, with POU selector and zoom;
        /// TemplatePouLayout parses XML (error on broken/empty). smoke Test 27 (341 checks).
        /// 1.37 = F129: an imported SCADA POU export (242134234234.xml) is parsed again.
        /// XmlTextGuard decodes the file (BOM/UTF-8 with a per-byte Windows-1251 fallback for
        /// mixed encodings — Russian text is preserved), finds characters invalid in XML 1.0
        /// (0x08 backspace in KLPath, "&#8;" refs) with code/line/column/attribute/example and
        /// replaces them with textual escapes (0x08 -> \b). Import shows TemplateXmlIssueWindow
        /// ("Отменить импорт" / "Заменить на \b и продолжить"); templates with such characters
        /// are NOT written to the DB (TemplateXmlException gate in SaveDataOutTemplate/
        /// SaveDataInTemplate/SaveMasterTemplate/SaveInlineTemplate/SaveLogic/SaveDataTemplate).
        /// Reading is tolerant but no longer silent: Parse/ParseTextObjects/BuildPages report
        /// warnings, ParseTemplateObjects walks blocks 31/34 directly (a POU may hold several
        /// independent chains) and has an out-error overload, "Заполнить из шаблона" shows the
        /// reason when nothing is found. F128.1: the POU preview uses the same guard. Verified
        /// on the real file: 3 x 0x08, 7 objects (_1000_Z_9000.Kvit, ...CAUSES_1_32, TRUE,
        /// FALSE). smoke Test 28 (371 checks).
        /// 1.38 = F130: all DataGrid columns stretch proportionally to their CURRENT widths.
        /// Previously a table had one Width="*" column and fixed pixel columns, so resizing the
        /// window widened only that one and the rest had to be dragged manually. The
        /// GridColumnStretch behavior (attached property "Proportional", wired via the implicit
        /// DataGrid style in Resources/Styles.xaml) converts every column to star units with the
        /// weight equal to its actual width on first layout: columns then grow/shrink
        /// proportionally on any resize, a manual drag is kept (star weight changes) and not
        /// reset, and MinWidth = 65% of the original width keeps tables scrollable instead of
        /// collapsing. smoke Test 29 (380 checks).
        /// 1.39 = F131: interface fixes in the Modbus blocks window — the bindings table is
        /// renamed "Таблица data привязок из IO List" (was "Привязки (DataOut) — M_BusBlock …")
        /// and got an external horizontal scrollbar at the bottom (Views/GridScrollSync, synced
        /// with the DataGrid's ScrollViewer like in the history window); that wide 14-column
        /// table opts out of F130 proportional stretch (fixed widths + scrolling instead of
        /// squeezing). Typo fixes: "ЗЗЗаписать"/"ЗЗаписать" -> "Записать привязки в IO_LIST",
        /// "параллленно" -> "параллельно", "иИмя объекта" -> "имя объекта" (similar duplicated
        /// letter artifacts were scanned across .cs/.xaml and fixed). smoke Test 30 (388 checks).
        /// 1.40 = F132: the master unit of a template is *packet logic* — one master (normal
        /// packet) or TWO masters connected by common logic (main + RESERVE of the SAME Modbus
        /// packet: a redundant connection to the same data). Previously Write accepted only
        /// components with exactly one master, so ModbusTCP_reserv_by_change_v0 (main and RESERVE
        /// wired through shared AND/REQ logic in one component) failed with "в шаблоне нет блока
        /// мастера, обвязанного только своими объектами" and no XML was produced at all. Now
        /// AnalyzeUnits (shared by Parse and Write) splits blocks into components: 1-2 masters =
        /// unit, 3+ = ambiguous (warning), no masters = common logic; the whole component is
        /// cloned once per main packet, the RESERVE master gets its own name (twin plan name or
        /// "{main}_reserve") and IV/CardId from the reserve connection (twin F68; without a twin
        /// — main parameters + warning), twin packets no longer produce a second cluster,
        /// TemplateInfo reports UnitCount/ReserveInUnit/Splittable and a clear error for
        /// unsplittable templates; one unusable template no longer aborts the whole export —
        /// WriteProtocolSplit skips the group, split export skips the pair/data file with a
        /// warning. smoke Test 31 (413 checks, incl. the real DB template).
        /// 1.41 = F133: station-level master template is retired — in the slave stations table
        /// (SCADA_MB_SLAVE_RULES) the "Tpl packet" column is gone, because the master template is
        /// chosen per Typno (SCADA_TYPNO_MAP.MasterTemplate over M_Typno, F123) and otherwise by the
        /// station protocol (F125); the legacy MasterTemplate column stays in the DB (no data loss,
        /// not used for generation, an export warning lists stations still referencing it). In its
        /// place the table got the reservation flag "Резерв. master" (new SCADA_MB_SLAVE_RULES
        /// column Reserve YESNO, idempotent ALTER migration with backfill True for existing rows):
        /// it controls the main+RESERVE pair — with the flag off no reserve twin packet/master is
        /// built even when a reserve IP is filled (warning F133), with the flag on the behaviour is
        /// the previous one (F68 twin). The bindings table lost the extra thin slider added in
        /// F131: it keeps only the native horizontal scrollbar of the grid (GridScrollSync removed).
        /// smoke Test 32 (429 checks).
        /// 1.46 = F138: signals deleted by an import are MOVED (not copied, not just marked) into the new
        /// table IO_LIST_DEL — a full copy of the IO_LIST structure (all 133 columns + ID, no unique Tag
        /// index, so the same tag may be archived repeatedly) — so the old data survives the import.
        /// Two sources: (1) tags marked for deletion when documents are replaced (F2.11 — absent in the
        /// new file version): the reason is still written to REV_Description and the MarkedDelete audit
        /// record is kept, after which the row is copied to the archive and deleted from IO_LIST (rows
        /// marked by the older build are moved too on the next replacement); (2) the "Заменить" mode
        /// (F2.7): all rows are moved before the file is written (Clear() simply wiped them before).
        /// Repository: MoveAllToDeleted / MoveIdsToDeleted (INSERT INTO … SELECT of all columns + DELETE in
        /// one transaction, inside the import session when there is one). TableCreator.EnsureDeletedTable
        /// creates/migrates the archive (also guaranteed by EnsureServiceTables and before an import).
        /// UI: import mode renamed to "Заменить (старое → IO_LIST_DEL)", a confirmation before the
        /// replacing import names the archive, the replace-documents dialog and the help text updated,
        /// report shows "перенесено в IO_LIST_DEL: N" (ImportReport.MovedToDeleted). Test 36 (592 checks).
        /// 1.47 = F139 + F140. F139: document identity (file + sheet) is compared through the new
        /// DocumentRef helper — leading/trailing whitespace (incl. NBSP) and case are ignored. Root cause
        /// found in a real DB: REV_Sheet was stored as " SIS-EN" while the replacement search used
        /// [REV_Sheet] = 'SIS-EN', which returned 0 rows, so missing tags were never marked or moved
        /// ("silent zero"). GetDocuments normalizes/deduplicates the document list, the replacement
        /// matches rows IN MEMORY (no SQL equality), returns ReplaceDocumentResult (Tags/Scanned/Relined),
        /// ImportService emits W009_ReplaceDocumentNotFound when the chosen documents match 0 rows and
        /// logs "сверено/перелиновано", ImportReport got ReplaceScanned/Relined (Summary shows them),
        /// IsSameDocument/IsReplacedDocument use DocumentRef (no false Duplicate). F140: the archive is
        /// usable — new window "Архив удалённых сигналов (IO_LIST_DEL)" (menu Таблица + toolbar button):
        /// filters Tag/file/sheet/system/period, multi-select, "Восстановить выбранные", "Восстановить
        /// все по фильтру", Excel export. The archive got service columns SRC_ID (original row ID) and
        /// SRC_Table (source table; the archive ID is its own counter, so rows of different tables with
        /// equal IDs no longer collide) - migrated by EnsureDeletedTable/EnsureServiceTables. Restore is
        /// the reverse move (INSERT into IO_LIST + DELETE from the archive in one transaction, original
        /// ID kept when free, otherwise a new one), audit action Restore (blue in history, Restore column
        /// in the report), rows whose tag already exists in the table stay in the archive (unique Tag
        /// index), rows of another table are skipped. Verified on a copy of the user DB: 2202-EZY-10002
        /// moved to IO_LIST_DEL and restored with the original ID. Tests 37/38 (689 checks).
        /// 1.48 = F141: the audited fields of an import are selectable — new button "Поля аудита…" next
        /// to "Импорт с аудитом" (import window, section 2) opens a checkbox list of the profile columns
        /// (IO_LIST or MODBUS_MAP, with the field purpose and a search box, buttons Все / Снять все /
        /// Только привязанные). The set limits ONLY the IO_LIST_Audit records: all data is still written
        /// to the table (upsert is untouched), an unchecked field simply produces no history row.
        /// Service events are never filtered (CriticalError, MarkedDelete, Restore, Duplicate,
        /// TagCleaned, "(все записи)", "Строка карты") — fields outside the profile set are always
        /// audited. Model AuditFieldSet (Known/Selected, IsAudited, Serialize/Parse "v1:…", Summary);
        /// AuditService.Fields is the single filter point (Insert/Update/Delete only), ImportOptions.
        /// AuditFields flows through ImportService (restored in finally) and ModbusImportService;
        /// the report/log names the filter ("аудит: N из M полей"). The choice is stored in the new
        /// service table APP_SETTINGS (key AuditFields:{profile}, created/migrated by
        /// EnsureServiceTables; no row = all fields), so it survives restarts and travels with the DB.
        /// Test 39 (748 checks).
        /// 1.45 = F137: right-click "Предпросмотр POU" on a row of the packets table and of the
        /// data-bindings table of the Modbus blocks window shows the code GENERATED for that row.
        /// The XML is rebuilt on every click by the very same services as the export
        /// (WriteProtocolSplit for the master block, WriteMulti with allowDefaultTemplate: false
        /// for the data chains) — nothing is stored in the DB and no file is written: every input
        /// (templates, Typno rules, variable maps, settings, plan row) is already in the DB, so a
        /// snapshot would be a second source of truth with a stale state. MbPreviewScope picks the
        /// preview scope: a packet, or the packet narrowed to ONE binding (ScopeToBinding) so the
        /// chain of exactly that data field is shown with its own Typno/columns; reserve packets
        /// are previewed through their main twin (F68) because WriteMulti drops reserve rows.
        /// Master/data/both variants (Merge is now public — it returns the merged document, which
        /// fixes a lost data part). The window got a "what is shown" line (packet/binding, template,
        /// addressing, "ID условные (Base T11/card)") and a red warnings panel (F33/F84/F135/…),
        /// so a chain that differs from the template is explained. Test 35 (553 checks).
        /// 1.44 = F136: the POU preview window shows the input/output pin names of the functional
        /// blocks and draws the text comments with the text settings taken from the template.
        /// A pin name is the THIRD field of the link ends (FirstPoint FP = output of the source
        /// block, LastPoint LP = input of the target block) and the label sits on the link anchor
        /// (PointList PL: first point for an output, last point for an input; a link without points
        /// falls back to the middle of the block edge). Blocks got Inputs/Outputs lists, CI/CO
        /// counts from Params and the IsFunctional flag (GROBJTYPE 35/36/37). Only NAMED pins are
        /// drawn (Result, bytes_order, Byte_0…); numeric ISaGRAF indices ("0", "1") are hidden but
        /// counted (NumericPortCount shown in the status line) and repeated links of one pin do not
        /// duplicate the label. The primitive PARAMS are parsed by the new PouPreviewTextStyle:
        /// only [TEXT] becomes the caption, while [USERFONT] = size;face;flags;color (points → px
        /// ×96/72, flag 1 = bold, flag 2 = italic, COLORREF 0x00BBGGRR → #AARRGGBB), [LINEHEIGHT]
        /// and [HINT] are applied when drawing; [FONTID] and [DELTAST] are kept in the model and in
        /// the tooltip (WPF has no letter spacing — documented limitation). The preview bounds take
        /// the pin label width and the real text width/height into account, so edge labels are not
        /// clipped. UI: new "Порты" checkbox (on by default), the block tooltip lists the pins with
        /// their CI/CO counts, the status line shows "портов: N (числовых скрыто: M)". Pin labels sit
        /// ABOVE the connection line (bottom of the text `PortLabelLineGap` = 2px over the pin),
        /// otherwise the line crossed the middle of the input/output name; the same geometry is used
        /// by ComputeBounds, so a label above the top edge is not clipped.
        /// Test 34 (510 checks, incl. the real templates of Work\_Шаблоны).
        /// 1.43 = F135: the "main data template" mechanism is removed — the binding template is
        /// chosen ONLY by the Typno rule ("Сопоставление Typno → шаблон привязок", SCADA_TYPNO_MAP):
        /// the group "Основной data-шаблон" (name box, captions), the "Сделать основным" button for
        /// data templates, the DataOutTemplateName setting (moved to ObsoleteSettingKeys) and the
        /// active-template status are gone; the data list keeps "Из файла…/Проверить/Удалить/Код"
        /// and the "Проверить" outcome is shown under the list (DataCheckText). Generation passes
        /// allowDefaultTemplate: false to WriteMulti, so a rule without a template (and a signal
        /// without a rule) does NOT clone any fallback chain — the binding stays simple and F135
        /// warnings go to the log/status; with no templated rules at all the bindings file is the
        /// historical simple one. Object mapping is keyed by the SELECTED list row. UI: the
        /// "Станции slave" table moved inside the "① Шаблоны пакетов (Master)" tab, directly above
        /// "Пакетирование". smoke 465 checks.
        /// 1.42 = F134: the inline XML editors are gone from the Modbus blocks window
        /// ("XML-шаблон (структура одного запроса)" and "XML-шаблон привязок") — the body is
        /// edited ONLY in the code window ("Код"), and the active template is chosen in the lists:
        /// "Сделать основным" for a master template (its own protocol, TCP/RTU, saved to
        /// SCADA_MB_SETTINGS immediately) and for a read/logic data template (write templates are
        /// rejected), "Проверить" parses the SELECTED row without switching the active template,
        /// captions "Активные: TCP … RTU …" / "Основной: …" show what generation will use, the
        /// code window got its own "Проверить" (same parser as generation, validator passed by the
        /// caller). Legacy SCADA_MB_TEMPLATE rows ("current"/"dataout") are migrated ONCE into
        /// named templates (deduplicated by body, primary assigned when empty, row cleared;
        /// on a write error the body stays and is used as a fallback). Stale-body bug fixed:
        /// SaveTemplateCode/SaveMasterTemplateCode/MakePrimary*/list reloads invalidate the parsed
        /// template cache and Build/Export always re-read the active body, DataTemplateContext
        /// resolves the main template from the DB (cached text removed). Removed dead code:
        /// SelectedData(In|Out)Template, SaveMasterTemplateAs, LoadMasterTemplate(In)toEditor,
        /// SaveDataOutTemplateAs, LoadDataOutTemplate(IntoEditor), DeleteData(In|Out)Template,
        /// AddDataInFromFile, PromptTemplateName and the unwired
        /// OpenMasterTemplateFromFile_Click. Audit follow-up: the "Проверить" outcome goes to the
        /// dedicated captions (MasterCheckText/DataCheckText), so TemplateStatus/DataOutTemplateStatus
        /// keep describing the ACTIVE template; the legacy migration no longer switches an already
        /// chosen primary TCP template (hadPrimary is taken before LoadMasterTemplateList, because
        /// F125 fills the first TCP template and the migrated body never became primary); the
        /// migration message is appended to the window status line (TemplateMigrationNote);
        /// deleting the active master template recomputes the choice (F125), saves it and re-checks
        /// the body; manual edits of the template names (Settings.PropertyChanged) refresh the
        /// captions and drop the parsed body cache. smoke Test 33 (470 checks).
        /// 1.10 = F114: mask & is only a component boundary (no automatic '-'); default tag mask
        /// uses explicit '-' separators; smoke 225 checks.
        /// 1.9 = F113: fill M_Bit from combined M_Address (register+bit, e.g. 32.1);
        /// all IO_LIST rows in the Modbus addressing window, selected rows in the main grid.
        /// 1.8 = F112: data templates without DataOut/DataIn are classified as logic and
        /// applied as supplementary non-Modbus templates to any Typno; smoke 202 checks.
        /// 1.7 = F111: split station IP/mask/port columns in IO_LIST and SCADA_MB_SLAVE_RULES,
        /// controlled read/write buttons and compact grid headers; smoke 195 checks.
        /// 1.6 = F110: F105 now deletes unbound BIT objects even when their mapping
        /// row contains {M_Marka} or a literal; only Address mode keeps them. This
        /// includes var objects, receivers and write/simple template roots. The
        /// removal decision is made before card creation; smoke Test 11 extended.</summary>
        /// 1.49 = F142: новый модуль «SCADA → Генерация технологических объектов на POU…» — окно
        /// открывает библиотеку типов SCADA (экспорт .xml, SCADATA_VER 29: 48 типов, 241 шаблон)
        /// и перечень тех.объектов (.xlsx, лист TEHOBJ) и показывает СТРУКТУРУ схемы: группы →
        /// типы → шаблоны (TEMPLATES) → примитивы CONTENTS/grprim → связи [FP]/[LP]/[PL] со
        /// статусами resolved/empty/zero/missing; вкладки «Состав типа (ISA)», «Каналы типа»,
        /// «Тех.объекты (TEHOBJ)». Разбор потоковый (XmlReader + ReadSubtree) — 44 МБ не держатся
        /// в памяти; схема шаблона собирается в BufScadaPOUS (ScadaLibraryService.BuildPouXml) и
        /// открывается существующим окном предпросмотра POU (F128/F136), т.е. без второго
        /// рендерера. Границы подтверждённого формата: тел внешних блоков (TACSfbl/Системная) в
        /// экспорте нет, штатного экспорта экземпляра POU нет — модуль только показывает структуру.
        /// Test 40 (812 checks).
        /// 1.50 = F143: исправлена неверная привязка карточек Modbus-блоков (блок .DataIn/.DataOut
        /// мастера AOR32/DOR ссылался на карточку ЧУЖОГО объекта AIR32). Причина: в склейке
        /// проходов WriteProtocolSplit (разные мастер-шаблоны по Typno) второй проход начинал
        /// счётчик cardId с того же значения (ShiftSettingsForSecondPass читал cardId через
        /// MaxIntAttr(Block/@cardId), а он лежит в Block/Params → всегда 0), поэтому
        /// MergeSplitResults перенумеровывал карточки второго документа, а MasterMeta оставался
        /// старым — .DataIn/.DataOut получали чужой cardId. Исправление: ShiftSettingsForSecondPass
        /// использует MaxCardId (Block/Params/@cardId + rec/@ID) и сдвигает BaseCardId за первый
        /// результат; MergeSplitResults пересчитывает MasterMeta по карте перенумерации и
        /// сверяет её с фактическими мастер-блоками PousXml (SyncMasterMetaWithPousXml);
        /// WriteMulti пишет в ISACARDSINFO только используемые карточки (было 7–14 лишних rec
        /// на data-файл); отсутствие мастера в метаданных даёт предупреждение F143; в окне
        /// «Генерация блоков Modbus» появилась кнопка «Проверить привязку карточек…»
        /// (Services/ScadaCardAuditService.cs: блок с cardId без rec, чужая карточка, дубли rec,
        /// неиспользуемые карточки). Проверено на рабочей БД 1130-K-301AB: было 226 ошибок
        /// привязки и 84 лишние карточки, после исправления — 0 и 0. Test 41 (827 checks).
        /// 1.51 = F143.1: исправлено падение окна «Генерация блоков Modbus (XML)» при открытии
        /// («Добавление значения в коллекцию типа UIElementCollection…»): при добавлении кнопки
        /// «Проверить привязку карточек…» в разметке был потерян открывающий тег
        /// CheckBox «Файлами: контроллер/станция/Typno», и его атрибуты остались «висячими».
        /// Разметка восстановлена; тест 41 дополнительно проверяет, что все .xaml проекта —
        /// корректный XML и в окне F13 есть и кнопка аудита, и галочка «Файлами: …». Test 41 (829 checks).
        /// 1.52 = F144: модуль «Генерация технологических объектов на POU» стал рабочим:
        /// два режима — «Технологические объекты» (строка перечня TEHOBJ → POU: шаблон берётся
        /// из поля «Шаблон», правила разрешения «Тип|Шаблон» → уникальное имя шаблона → шаблон
        /// по умолчанию при неоднозначности → имя типа/ID; токен {var} заменяется Маркой,
        /// каналы без токена получают марку префиксом, константы и вызовы ФБ не переименовываются)
        /// и «IO_LIST» (каркас следующего шага: привязки объектов шаблона в SCADA_TEMPLATE_VARS
        /// со Scope=pouobj и [Source], таблица TYPNO → шаблон библиотеки SCADA_POU_TYPNO_MAP;
        /// генерация XML из IO_LIST не выполняется — кнопка сообщает о следующем шаге).
        /// Добавлены вкладки «Объекты шаблона» (каналы 31, константы 34, вызовы 35/36/37, подписи 1
        /// с агрегацией повторов) и «TYPNO → шаблон»; предпросмотр POU по строке в окне F128/F136;
        /// генерация файлов с раскладкой по контроллерам (поле «КОНТРОЛЛЕР») и шаблонам
        /// «Контроллер_Тип_Шаблон_N.xml» с пагинацией «POU в файле»; лист перечня читается и как
        /// «TEHOBJ», и как «Техн.объекты». Test 42 (916 checks).
        /// 1.53 = F145: имена объектов data-шаблонов по токену {M_BusBlock} больше не зависят
        /// от устаревших колонок IO_LIST. Колонки M_BusBlock/M_BusDataOut/M_BusBlockRes/
        /// M_BusDataOutRes пишутся только кнопкой «Записать привязки в IO_LIST»; после смены
        /// BlockNamePattern (…_{Typno} → …_{Typno}_M) в базе осталось прежнее имя, и объект
        /// NAME_PACK_TCP_MAINE_LINK получал «_MB_2622_PK_102_AI32_LINK» вместо
        /// «_MB_2622_PK_102_AI32_M_LINK» (источники DataOut при этом были уже плановыми).
        /// Добавлен ModbusBlockPlannerService.PlanColumns: четыре plan-поля берутся из плана
        /// (BlockName/DataOutExpr/резервная пара), пусто в плане — колонка убирается (явное
        /// F33 вместо ссылки на несуществующий блок), расхождение с IO_LIST — предупреждение
        /// F145 один раз на (пакет, колонку). Используется в ScadaDataOutXmlService (объекты
        /// data-шаблонов, приёмники, тексты [TEXT]) и ScadaTemplateXmlService (F38/F52/F101).
        /// Test 43 (932 checks).
        /// 1.54 = F146: выгрузка результатов аудита в Excel «по полям» — кнопка «Выгрузить по полям...»
        /// окна истории сохраняет книгу «источник_Audit.xlsx» (источник — фильтр «Файл» REV_FileName,
        /// при пустом фильтре — имя открытой базы). Первый лист «Сводка»: одной многострочной ячейкой
        /// «поле — количество изменений» (как просил заказчик) + таблица «Поле | Изменений | Insert |
        /// Update | Delete | … | Вкладка», где ячейки имени поля и вкладки — внутренние гиперссылки
        /// (Excel допускает одну ссылку на ячейку, поэтому строки сводного текста не кликабельны).
        /// Далее вкладка на каждое изменённое поле: «Tag | Поле | Было | Стало | Действие | Дата |
        /// Файл | Вкладка | Система | Автор», цветовая разметка действий как в общей истории,
        /// автофильтр и закреплённая шапка; имена вкладок санитизированы (≤31 символ, без
        /// []:*?/\\) и уникализированы («~2»), порядок — по убыванию количества изменений.
        /// Раскладка вынесена в Models/AuditFieldExport.cs (группировка, имена, имя файла).
        /// Test 44 (978 checks).
        /// 1.55 = F146.1: лист «Сводка» стал кликабельным списком полей — вместо одной многострочной
        /// ячейки каждая строка «поле — N» это отдельная ячейка-гиперссылка на вкладку поля (Excel
        /// допускает лишь ОДНУ ссылку на ячейку, внутри части текста ссылку задать нельзя: hyperlink
        /// в OOXML привязан к диапазону ячеек, rich-text runs ссылок не поддерживают), шапка таблицы —
        /// «Поле — изменений | Insert | … | Restore | Вкладка», под списком строка «Итого — N» с
        /// суммами по действиям (без ссылки), автофильтр не включает итог. Точка входа добавлена в
        /// главное окно: меню «Импорт → Аудит по полям (Excel)...» и кнопка тулбара «📊 Аудит по полям»
        /// (окно истории открывается немодально и сразу показывает диалог сохранения); кнопка окна
        /// истории переименована в «📊 По полям (аудит)...». Test 44 (989 checks).
        /// 1.56 = F147: переименование тегов при импорте. При замене документов удалённые сигналы
        /// (IO_LIST_DEL) сопоставляются с добавленными этим импортом по связанным полям (поля,
        /// замаппленные из Excel, без Tag/Code/PTag_*/REV_*; нормализация пробелов и регистра,
        /// процент = совпало / сравнено). Кандидаты блокируются по Title/Service/«скелету» тега и
        /// назначаются жадно один-к-одному по убыванию процента; пара с отрывом меньше Margin
        /// (10 п.п.) — спорная. Порог из настроек (APP_SETTINGS, ключ TagRename:{профиль}) задан —
        /// пары применяются автоматически, пуст — открывается окно анализа с парами по убыванию %,
        /// отличиями по полям и выбором (все ≥ порога / все / снять). Применение — склейка:
        /// новая строка удаляется, старая возвращается (из архива) с новым тегом и полями новой,
        /// ID и поля вне файла (M_*, CBL_*, EQP_*) сохраняются, PTag_* пересчитываются. Аудит:
        /// TagRenamed (старый → новый тег + MatchPercent, новая колонка IO_LIST_Audit), Update по
        /// отличающимся полям, Restore и Delete поглощённой строки; действие видно в истории
        /// (зелёным, колонка «Совпадение, %»), выгрузках Excel и отчёте F7.8 (колонка TagRenamed).
        /// Test 45 (1098 checks).
        /// 1.57 = F147.1: аудит не ведётся по производным полям. По замечанию заказчика: `PTag_*`
        /// дублируют Tag (достаточно отслеживать сам Tag), а генерируемые `REV_*` (REV_FileName,
        /// REV_Sheet, REV_RowNumber, REV_Author, REV_DateEntered, REV_DateModified) являются
        /// производными от документа и служебных дат. AuditService.IsFieldAudited для действий
        /// Insert/Update/Delete отбрасывает колонки Schema.AutoColumns — в IO_LIST_Audit идут только
        /// Tag и поля данных, отмеченные в «Полях аудита»; служебные события с FieldName =
        /// «REV_Description» (MarkedDelete), CriticalError, Restore, Duplicate, TagCleaned,
        /// TagRenamed сохраняются. Перелиновка документа (F2.16) в историю как Update REV_FileName
        /// больше не пишется (видна в данных и в счётчике Relined отчёта F139). В списке «Поля
        /// аудита» генерируемых колонок не было и нет (профиль = AvailableColumns без AutoColumns).
        /// Test 39 расширен (+11 проверок), Test 45 (+1). Test 45 (1098 checks).
        /// 1.58 = F148: перечень технологических объектов читается и из .xls (Excel 97-2003) —
        /// основной формат заказчика, — а не только из .xlsx: новый Services/SheetGrid.cs
        /// (ISheetGrid/ISheetGridBook, SheetGridFactory) определяет формат по СИГНАТУРЕ файла
        /// (OLE2/BIFF8 → NPOI/HSSF без установленного Excel, ZIP/OOXML → ClosedXML) и отдаёт лист
        /// простой сеткой текстовых значений (числа без хвостовых нулей, даты «гггг-ММ-дд»,
        /// формулы — кэшированное значение). ScadaTechObjectReader выбирает лист: имя TEHOBJ и
        /// русские алиасы («Техн.объекты», …) → иначе ЛЮБОЙ лист, на котором распознаётся шапка F12
        /// (в образцах заказчика лист называется «Sheet1», а TEHOBJ стоит лишь значением в колонке
        /// «Раздел»); выбор по шапке показывается предупреждением «лист TEHOBJ не найден — прочитан
        /// лист «Sheet1» (шапка F12 в строке 4)». Если шапки нет ни на одном листе — ошибка
        /// перечисляет листы с числом строк и объясняет формат (4 строки шапки, данные с 5-й);
        /// файл .xls, который на самом деле HTML/CSV, даёт подсказку пересохранить как .xls 97-2003
        /// или .xlsx. ScadaTechObjectFile получил Format и SheetPickedByHeader, сводка называет
        /// лист, строку шапки и формат; диалог окна F142/F144 принимает *.xls;*.xlsx;*.xlsm, статус
        /// показывает выбранный лист/формат. Test 46 (41 check, реальный образец
        /// Work\_Генерация POU по таблице техн.объектов\ТехОбъекты_DVG.xls — 8 строк).
        /// 1.59 = F149: замена data-/мастер-шаблона при импорте. «Из файла…» для шаблона, который
        /// уже есть в перечне, спрашивает «шаблон «X» уже есть … заменить?» (Да/Нет; отказ —
        /// в БД ничего не пишется) — раньше тело молча перезаписывалось, а в перечне оставались
        /// старые версия/время импорта и старые объекты. После замены версия (ревизия) и время
        /// импорта обновляются и сразу видны в перечне: MbDataTemplateRow стал INPC, а
        /// LoadDataOutTemplateList копирует Version/SavedAt (раньше — только Id/Body/FilePath/Mode).
        /// Ревизия сквозная: ScadaTemplateStore.MaxVersion берёт максимум по SCADA_ALGO_/DATAOUT_/
        /// DATAIN_TEMPLATES, поэтому при смене вида шаблона (логика ↔ чтение ↔ запись) версия
        /// продолжает расти, а не начинается с 1. «Старый шаблон удаляется полностью»:
        /// ModbusBlockPlannerService.PruneTemplateVars оставляет в SCADA_TEMPLATE_VARS только
        /// объекты с такими же именами (значения колонки/литерала/режима сохраняются), строки
        /// исчезнувших объектов удаляются, легаси-строки и чужие шаблоны не трогаются; пустой
        /// набор (тело не разобрано) — no-op. Чистка выполняется и при сохранении из окна «Код».
        /// Импорт вынесен в тестируемые ImportDataTemplateFile/ImportMasterTemplateFile,
        /// решение о замене принимает ConfirmTemplateReplace (по умолчанию MessageBox).
        /// UI: из окна «Генерация блоков Modbus» убраны внутренние линии-разделители
        /// (4 горизонтальных + 4 вертикальных GridSplitter внутри левой панели вместе с их
        /// «дорожками» 4 px) — перетаскивание осталось только между левой и правой панелями.
        /// Test 47.
        /// 1.60 = F150: одна кнопка сохранения и имя мастера в шаблонах.
        /// (1) Из окна «Генерация блоков Modbus» убраны кнопки-дубликаты «Сохранить правила
        /// SlaveId» и «Сохранить сопоставление Typno»: SaveAllSettings и так вызывал SaveRules
        /// и SaveTypnoMap, а их статусы тут же затирались строкой «Настройки сохранены».
        /// Теперь SaveRulesCore/SaveTypnoMapCore возвращают счётчики (и ошибку), а статус один:
        /// «Настройки сохранены (правил SlaveId: N, сопоставлений Typno: M)» либо «Ошибка
        /// сохранения: …». Команды SaveRules/SaveTypnoMap остались для программных вызовов,
        /// подсказки «Добавить/Удалить» станций и Typno ссылаются на общую кнопку.
        /// (2) Имя блока мастера в шаблоне может быть любым (напр. Name_pack_tcp_maine): оно
        /// подменяется именем экземпляра пакета, хвост шаблонного имени остаётся (.Error,
        /// .Busy, _LINK). Мастер опознаётся по связке «блок ↔ объект библиотеки» (IsaObjId +
        /// ISAOBJSINFO); добавлен fallback F150 — объект библиотеки, в имени которого есть
        /// MASTER (MB_MODBUS_MASTER, MB_TCP_MASTER_V2), с примечанием в сводке шаблона.
        /// (3) «Окончание» в перечне «Объекты мастер-шаблона» можно не заполнять: в гриде
        /// появилась read-only колонка «По шаблону» (MbDataTemplateRow.DefaultEnding —
        /// хвост после имени мастера из разбора шаблона, в БД не пишется), статус заполнения
        /// перечисляет окончания. Заполненное «Окончание» по-прежнему заменяет хвост.
        /// Test 48.
        /// 1.61 = F146.2: в выгрузке аудита «по полям» имя файла полученных данных — первая
        /// колонка. Требование заказчика: «на сводной и других вкладках первым столбцом должно
        /// быть имя файла полученных данных; в конце сводной общие цифры изменений как есть».
        /// «Сводка»: колонка 1 — «Файл» (AuditFieldExport.FileLabel: у поля один файл — как есть,
        /// несколько — перечисление через «; » по алфавиту с обрезкой до 80 символов, пусто —
        /// пустая ячейка), колонка 2 — кликабельная строка «поле — N» (SummaryLabelColumn),
        /// счётчики действий — с колонки 3 (SummaryActionsColumn), последняя — «Вкладка».
        /// Строка итогов осталась «как есть»: «Итого — N» в колонке поля и те же суммы по
        /// действиям (Excel-раскладка не изменилась, только сдвинута на одну колонку).
        /// Вкладки полей: шапка вынесена в AuditFieldExport.FieldHeaders — «Файл | Tag | Поле |
        /// Было | Стало | Действие | Дата и время | Вкладка | Система | Автор»; подпись файла
        /// строки — AuditFieldExport.FileLabel(record) (пустое имя — пустая ячейка). Test 44.
        /// 1.62 = F152: «рука» и зум колесом мыши в окне предпросмотра POU (F128/F136/F137).
        /// Требование заказчика: «добавь на предпросмотр POU руку, с помощью которой по левой
        /// кнопке мыши двигать можно отображение POU, и увеличивать или уменьшать с помощью
        /// колесика мыши». В панели окна появился переключатель «✋ Рука» (ToggleButton HandCheck):
        /// в этом режиме Scroller получает курсор Cursors.Hand, а PreviewMouseLeftButtonDown/Move/Up
        /// перетаскивают холст — захват мыши (CaptureMouse), смещение прокрутки считает
        /// PouPreviewNavigation.PanOffset(начальное смещение, точка нажатия, текущая точка) и
        /// применяет через ScrollToHorizontalOffset/ScrollToVerticalOffset; щелчок без движения
        /// (сдвиг меньше DragThreshold = 3 px) холст не двигает, при перетаскивании курсор
        /// Cursors.SizeAll, LostMouseCapture и выключение «Руки» завершают жест (EndPan).
        /// Выключенная «рука» ничего не меняет — клики и подсказки объектов работают как раньше.
        /// Колесо мыши масштабирует БЕЗ Ctrl (раньше зум был только Ctrl+колесо, а простое колесо
        /// прокручивало): шаг берётся из списка «Масштаб» (ZoomStepAfterWheel, 50…200 %, «Fit» не
        /// выбирается), точка под курсором остаётся на месте (ContentCoordinate + ZoomAnchorOffset —
        /// зум «в курсор»), затем UpdateLayout и прокрутка. Дублирующий расчёт масштаба в ApplyZoom
        /// заменён на ScaleForStep. Чистая арифметика навигации — Services/PouPreviewNavigation.cs
        /// (проверяется смоук-тестом); окно одно на все предпросмотры (шаблон F128, порты F136,
        /// сгенерированный код F137, схема библиотеки F142). Test 49.
        /// 1.63 = F153: руководство пользователя в HTML и кнопка «❓ Help». Требование заказчика:
        /// «напиши мануал к программе в html, вызывающийся по кнопке Help». Появился файл
        /// IO_PJT/Help/manual.html (~48 КБ, 15 разделов с оглавлением и ссылками «к содержанию»,
        /// оформление + стиль печати): о программе, требования и запуск, база и таблица, импорт
        /// IO LIST (шаги, режимы, аудит, «Поля аудита», переименование Tag, дубликаты, W009),
        /// карта Modbus и адресация (план-поля/F145), просмотр и правка, история и отчёт по полям
        /// (сводка с первой колонкой «Файл» — F146.2), архив IO_LIST_DEL, разделы SCADA (перечень
        /// тех.объектов, генерация блоков Modbus: маски, мастер-шаблоны с произвольным именем и
        /// примечанием F150, «Окончание»/«По шаблону», data-шаблоны и Typno, станции slave и одна
        /// кнопка «Сохранить настройки», пакетирование), предпросмотр POU («✋ Рука» и зум колесом —
        /// F152), типовые алгоритмы и POU по тех.объектам, коды ошибок, частые вопросы, версия.
        /// Файл включён в проект как Content с CopyToOutputDirectory=PreserveNewest — лежит рядом с
        /// exe (Help\manual.html). Services/HelpService.cs: ResolveManualPath ищет файл в каталоге
        /// программы и до 6 уровней вверх (запуск из bin\Debug), Exists/Open — открытие в браузере
        /// по умолчанию (Process.Start с UseShellExecute, без WebView2/IE), при отсутствии файла
        /// понятная ошибка. Кнопка «❓ Help» в тулбаре главного окна и пункт меню «Справка →
        /// Руководство пользователя (HTML)…» вызывают HtmlHelp_Click → HelpService.Open; краткая
        /// справка (A3 HelpWindow) осталась отдельным пунктом и получила кнопку «Открыть полное
        /// руководство (HTML) в браузере…». Test 50.
        /// 1.64 = F154: «Генерация POU по таблице тех.объектов» выдавала КАРКАС схемы — блоки, связи,
        /// подписи без шапки Common, без карточек (ISACARDSINFO) и без IsaObjId/IV, поэтому импорт в
        /// SCADA не создавал ни переменных (тегов), ни привязки POU к контроллеру/ресурсу: результат
        /// «не работает». Новый Services/ScadaPouFileBuilder.cs собирает ПОЛНЫЙ POU формата выгрузки
        /// экземпляра (BufScadaPOUS) по строке перечня + шаблону библиотеки:
        /// (1) Common (VER/Project/isCut/isFFB/ControllerTypeName/ControllerID/ResuorceID) — из
        /// настроек (ключи Pou.* в SCADA_TEHOBJ_SETTINGS, вкладка «Параметры POU (F154)»);
        /// (2) OnePOU ID/NAME/isFBD/GroupID/Enabled/POUNum/Disc + PARAMS (DPARAMS=3, размеры страницы,
        /// SHABLONPAGEID, FONCOLOR, PRINTWIDTH/PRINTHEIGHT, PRINTPAGEA4=8);
        /// (3) Blocks: Info = имя карточки (Марка + ISAOBJ/PREFIX), T11Text=[TEXT], CI/CO из шаблона,
        /// VMODE, Commented, IsaObjId = OBJMSID примитива, cardId — новый ID карточки, IV =
        /// ISAOBJ/INITIALVALUE (пустой INITIALVALUE — пустой <IV/>, как в эталоне); порядок блоков —
        /// по убыванию GROBJTYPE (как в выгрузке SCADA); некарточные блоки получают TYPENAME
        /// (PACK32), текст константы или имя встроенной операции по IsaObjId (-33=OR, -12=AND,
        /// -32=NOT, -9==, -1=* — в библиотеке имён нет, они сняты с выгрузок заказчика, настройка
        /// «Имена встроенных блоков»);
        /// (4) Gotos, Links с атрибутами Negative/asPointer/UserEdit/Color/GetBitNum(=[BN])/ConvertTo(=[CT]),
        /// PointList/FirstPoint/LastPoint с ID концов, пересчитанными на новые T11ID, и портами шаблона;
        /// (5) GrObj/OnePrim с SourceT11ID, OBJTYPE=1, GRNUM, DRAWTYPE, PenParams/PenColor/BrushColor/
        /// GradColor, ScriptName и PARAMS подписи;
        /// (6) ISAOBJSINFO (используемые объекты библиотеки: ID/Info/LibName), ISACARDSINFO (Info =
        /// Марка+PREFIX, Name = NAME строки + ISAOBJ/DISC, KLPath = USERGROUP с разделителем 0x08 без
        /// корня «[ВСЕ]», IsRetain=-1, SSize), COLORSTYLES — записи проекта из настройки;
        /// (7) ID условные и уникальные: BasePouId/BasePouNum, BaseT11Id, BaseCardId + шаг IdStride
        /// между POU (на один POU уходит до 40 ID элементов и до 100 карточек), карточки нумеруются
        /// в порядке Info (ordinal) — при этом порядок и ID совпадают с эталоном _2622_PM_7001A.xml.
        /// Разделитель 0x08 в KLPath недопустим в XML, поэтому пишется через плейсхолдер и подставляется
        /// после сериализации (файл — UTF-8 с BOM, декларация, пустые элементы как <Gotos/>/<IV/>).
        /// Чего в библиотеке нет (отличия от выгрузки живого экземпляра — документированы): Link/@Negative
        /// и @UserEdit (правки экземпляра — вынесены в настройки), координаты после ручных перемещений,
        /// изменённые вручную тексты подписей. ISAOBJ/DISC добавлен в модель состава (ScadaLibraryIsa.Disc).
        /// Предпросмотр окна (F128/F136) и генерация используют ОДИН сборщик; после записи файлов
        /// выполняется аудит карточек F143 (ScadaCardAuditService). Сверка с эталоном заказчика:
        /// 17 блоков, 16 связей, 3 подписи, 11 карточек, IsaObjId/Info/CI/CO/IV/GetBitNum/порты/
        /// KLPath/ISAOBJSINFO/COLORSTYLES — совпадают. smoke Test 51.
        /// 1.65 = F154.1: исправлено падение окна «Генерация технологических объектов на POU» при
        /// переходе на вкладки «Структура схемы» и «Связи (FP/LP/PL)»: «A TwoWay or OneWayToSource
        /// binding cannot work on the read-only property "IsResolved" of type
        /// IO_PJT.Models.ScadaSchemeEdge». Причина — разметка F142: чекбокс-колонка «OK» таблицы
        /// связей была привязана как <c>Binding="{Binding IsResolved}"</c>, а DataGridCheckBoxColumn
        /// по умолчанию создаёт ДВУСТОРОННИЙ биндинг, тогда как IsResolved — вычисляемый предикат
        /// (только чтение). Теперь привязка односторонняя (Mode=OneWay), как у аналогичной колонки
        /// «Поле обязательно» в окне импорта. Тест 51 дополнен проверкой разметки: любая
        /// DataGridCheckBoxColumn, привязанная к вычисляемому свойству (IsResolved/HasMissingEnd/
        /// IsConnection/IsFunctional/IsBindable/IsChannel/HasVarToken), обязана иметь Mode=OneWay —
        /// так класс ошибки не вернётся в другие окна. smoke Test 51.
        /// 1.64 = F154: «Генерация POU по таблице тех.объектов» собирает ПОЛНЫЙ POU SCADA — шапка
        /// Common, блоки с Info карточки/IsaObjId/IV, Gotos, связи с атрибутами, подписи,
        /// ISAOBJSINFO/ISACARDSINFO/COLORSTYLES; параметры — на вкладке «Параметры POU (F154)».
        /// 1.65 = F154.1: чекбокс-колонки таблиц окна связаны односторонне (Mode=OneWay) —
        /// переход на вкладки «Структура схемы»/«Связи» больше не роняет окно.
        /// 1.66 = F155: несколько марок в одном POU — настройка «Марок на POU» (N РАЗНЫХ строк
        /// одного шаблона в одном OnePOU со смещением экземпляров по раскладке
        /// Вертикально/Горизонтально/Сетка, сквозными ID блоков и карточек, страницей под
        /// раскладку) и шаблон имени POU (токены {Марка}/{Марки}/{Шаблон}/{Кол}/{№}…).
        /// 1.67 = F155.1: COLORSTYLES проекта (15+ записей, несколько килобайт) больше не теряется:
        /// колонка [Value] в SCADA_TEHOBJ_SETTINGS была TEXT(255), и сохранение параметров POU
        /// падало целиком («The field is too small to accept the amount of data…»); теперь [Value] —
        /// MEMO (DDL + миграция существующих баз через ALTER COLUMN), схема читается одним запросом
        /// (GetColumnLengths), имена цветовых стилей сохраняются без потери символов («№»).
        /// 1.68 = F156: палитра цветовых стилей (COLORSTYLES) в сгенерированном POU. Цвет подписи в
        /// шаблонах — не цвет, а ССЫЛКА 0x20000000|(ID стиля − 1), палитра же хранится в библиотеке
        /// (в «Библиотека.xml» 31 запись). Теперь ScadaLibraryService читает COLORSTYLES, сборщик
        /// объединяет палитру библиотеки с полем настроек (поле приоритетнее), дописывает
        /// отсутствующий, но используемый стиль ID 160 (белый — по данным заказчика), всегда пишет
        /// раздел COLORSTYLES сразу после POUS и предупреждает о неразрешённых ссылках с ID и
        /// подписью; в окне — кнопка «Взять стили из библиотеки» и строка состояния палитры.
        /// 1.69 = F156.1/F156.2: подписи, лежащие ВНУТРИ блоков (легенда входов FCOM16/FCOM8 —
        /// в библиотеке 223 таких подписи в 31 шаблоне). В шаблоне порядок отрисовки задаёт MSORT,
        /// а в формате POU таких атрибутов нет: блоки (FBD) рисуются поверх графики GrObj, поэтому
        /// текст на POU не читается. Сделано: (1) `ScadaPouFileBuilder.CoveredLabels` — расчёт
        /// перекрытия подписи и блока (≥60 % площади) и предупреждение в отчёте генерации;
        /// (2) перекрытые подписи выводятся ПОСЛЕДНИМИ в `GrObj` («на первый план» среди графики,
        /// координаты не меняются); (3) настройка `Pou.CoveredLabelsInBlock` (флажок «Текст подписей
        /// из-под блоков — в блок») дописывает текст такой подписи в `Block/Params/@T11Text` —
        /// в FBD-слой, который всегда виден.
        /// 1.70 = F157: параметры POU по шаблонам. Прежние «Марок на POU», шаблон имени POU,
        /// раскладка, страница, POU в файле, подписи и базы ID задавались только глобально, хотя
        /// разные шаблоны требуют разного. Теперь в таблице SCADA_POU_TEMPLATE_SETTINGS (ключ
        /// «Тип|ID», пустое поле — наследовать общую настройку «Pou.*») и на новой вкладке
        /// «Параметры по шаблонам (F157)»: грид шаблонов с колонками «Марок/POU/общие/Свои»,
        /// форма выбранного шаблона с кнопками «↺» (наследовать), массовые операции
        /// (отметки, копировать в отмеченные, сбросить к общим), прогноз POU и пример имени.
        /// Генерация и предпросмотр собирают каждый POU по эффективным настройкам своей группы
        /// «контроллер × шаблон»; без строк в таблице поведение прежнее (1.69).
        /// 1.71 = F158: имя дописываемого стиля ID 160. В F156 отсутствующий в выгрузках библиотеки,
        /// но используемый шаблоном стиль дописывался с ВЫДУМАННЫМ именем «я_Белый», поэтому при
        /// импорте POU SCADA создавала новый цветовой стиль проекта с таким именем. Теперь имя —
        /// полное проектное (`ScadaPouFileBuilder.DefaultColorStyleName` = «N?_TenixClosedWindow»,
        /// указано заказчиком), цвет по-прежнему белый 16777215; запись добавляется только при
        /// реальной ссылке шаблона и отсутствии ID в настройке/палитре библиотеки; в строке
        /// состояния палитры и в отчёте видно, какое имя ушло в файл; имя/цвет можно переопределить
        /// своей записью в поле «Цветовые стили».
        /// 1.72 = F159: слой графики POU. В блоки (`ISAGraf/Blocks`) писалось ВСЁ, кроме связей и
        /// подписей, — в том числе рамки (2) и линии (7) шаблона; слой FBD в SCADA рисуется ПОВЕРХ
        /// графики, поэтому после импорта рамка (она шла последней, после блоков) закрывала текст
        /// подписей. Теперь блоки — только объекты логики (31/34/35/36/37), рамки/линии пишутся
        /// `GrObj/OnePrim` с кодом объекта из шаблона (как в выгрузке SCADA) и идут ДО подписей
        /// (подписи поверх); `CoveredLabels` считает перекрытием только блоки FBD, в сводке
        /// генерации появился счётчик «из них графики N».
        /// 1.73 = F160: имя дописываемого стиля ID 160 — «№», а не «N?». В F158 имя было взято
        /// из испорченной кодировки («N?_TenixClosedWindow» вместо «№_TenixClosedWindow» — та же
        /// порча «№», из-за которой F155.1 терял COLORSTYLES). По имени SCADA сопоставляет запись
        /// со стилем проекта, поэтому «N?» — снова чужое имя и новый стиль при импорте. Теперь
        /// `ScadaPouFileBuilder.DefaultColorStyleName` = «№_TenixClosedWindow» (U+2116, UTF-8
        /// E2 84 96); правки — константа, модель (`ScadaLibraryColorStyle.Display`), палитра
        /// по умолчанию, строка состояния, документация и руководство; в поле «Цветовые стили»
        /// имя по-прежнему переопределяется вручную.
        /// 1.74 = F161: текст подписи, перекрытой блоком, — только в БЕЗОПАСНЫЙ блок. В SCADA тег
        /// карточки собирается как UPPER(card.Info) + T11Text (F109), поэтому легенда FCOM16,
        /// записанная в T11Text блока С КАРТОЧКОЙ, меняла имя тега (риск подтверждён историей
        /// F109). Теперь перенос в блок с карточкой запрещён по умолчанию и включается отдельной
        /// настройкой `Pou.CoveredLabelsInCardBlocks` (только после проверки импорта), а подпись,
        /// которая всё равно не видна (слой FBD выше графики), можно не выводить вовсе —
        /// `Pou.DropCoveredLabels`. Правило собрано в одной функции
        /// `ScadaPouFileBuilder.CoveredLabelAction` (enum `ScadaPouCoveredLabelAction`), она же
        /// формирует текст предупреждения (что именно сделано с легендой: в блок / не выведена /
        /// оставлена невидимой); обе настройки есть и в общих параметрах, и в «Параметры по
        /// шаблонам» (2 колонки SCADA_POU_TEMPLATE_SETTINGS + миграция старых баз).
        /// 1.75 = F163: второй вид выдачи генератора — «код для вставки в POU» (.txt на каждый
        /// POU) в формате копирования схемы SCADA: `AGRAPH>>` + `<BufScada>` с `Common PageMode="4"
        /// PageID`= ID страницы POU, без обёртки `POUS/OnePOU/PARAMS`, с отступами 2/4/6/8/10 и
        /// только CRLF; `COLORSTYLES`/`ISAOBJSINFO`/`ISACARDSINFO` — только используемые этим POU
        /// (как в выгрузке заказчика `…DVG0033_1.txt`: 136 блоков, 128 связей, 24 OnePrim, 1 стиль).
        /// Сборка та же, что у XML (`ScadaPouFileBuilder.Build` → `ClipboardPous`), файлы пишет
        /// `WriteClipboardFiles` (UTF-8 без BOM + `_index.txt`), кнопка окна — «Код для вставки в
        /// POU (.txt)…». Зачем: импорт POU-файла порядок слоёв не передаёт (F161.1), а вставленный
        /// фрагмент можно двигать в редакторе — так подписи поднимаются над блоками FBD.
        /// 1.76 = F164: обновление шкал и уставок в XML тех. объектов SCADA (SCADA → «Обновление
        /// шкал и уставок (XML тех. объектов)…»). Значения из выгрузки лежат не в PARAMS, а в
        /// упакованном `IsaCard/@INITIALVALUE` (порядок полей = порядок типа блока по TACSfbl);
        /// новый кодек `ScadaIsaInitValue` разбирает/собирает `N(значение)`, кортежи и TIME/DATE
        /// и правит только целевые поля (повтор `4(0.0)` разворачивается, затем упаковывается
        /// обратно). Каталог типов `ScadaIsaTypeCatalog`: импорт `TACSfbl_all_*.txt` (CP1251),
        /// встроенный сид AD3_v2 (35 позиций) и ADR_v3 (27 значений: 21 + 3×T_out по 2),
        /// кэш в `SCADA_ISA_TYPES`. Объект ↔ точка IO_LIST — по Марке (Tag → MakeMarka,
        /// M_Marka/KKS; «Точно»/«Без «_»»/маска). Правила «параметр → цель» (Isa:Поле /
        /// PARAM:Атрибут / Calc:Gis|Wsig) по шаблонам, с галочкой «Вкл» у каждого параметра,
        /// хранятся в `SCADA_TEHOBJ_PARAM_RULES`, настройки — в `SCADA_TEHOBJ_SETTINGS`
        /// (строка `ObjParam.Settings`, профили F57). Значения берутся из полей IO LIST
        /// (Range_MIN/Range_MAX/LL/L/H/HH/Eng_Unit) с сохранением числа знаков (`0,00` → `0.00`),
        /// пустые — из умолчаний профиля (`_SP_HH`/`_SP_LL`/`_HLB` не трогаются; Gis/Wsig —
        /// заготовка под формулу, пока значения задаются настройками). Запись — только значения:
        /// структура файла, отступы, порядок узлов и BOM сохраняются (`ScadaTechObjectXmlWriter`
        /// правит текст атрибута, сверяя старое значение), отчёт — в Excel. Окно
        /// `ScadaObjParamsWindow`: файл и сводка, профили, каталог типов, правила с чекбоксами,
        /// привязка и умолчания, превью «было → стало», «Сформировать XML…». Смоук-тест 59.
        /// F164.1: обозначения полей AD3_v2 по спецификации заказчика (ШкН/АН/ПАН/ПН/ПВ/ПАВ/АВ/
        /// ШкВ/Гис/Тф/Кор/Сигн/…); `Wsig` (USINT) собирается `BuildWsigMask` — биты 0…5 по
        /// ВКЛЮЧЁННЫМ уставкам (An+PAn+PAv+Av = 51), бит 6 — `WsigRateControl` (115), явный
        /// `WsigMask` важнее, авто off + пустая маска = «вычисление не задано»; `Calc:Gis`/`Calc:Wsig`
        /// пишутся в одноимённые поля ISA-карты.
        /// 1.77 = F165: объединение разных шаблонов одного классификатора на одном POU. Правила
        /// (вкладка «Объединение на одном POU (F165)», ключ `Pou.MergeRules` в SCADA_TEHOBJ_SETTINGS,
        /// строка `Классификатор|1|Горизонтально|DISC|main;reserve|0`) объединяют строки ОДНОГО
        /// классификатора (последний сегмент USERGROUP, например SAI1000-01R) с общим признаком
        /// (по умолчанию «Описание» = DISC) в один POU, даже если строки ссылаются на разные шаблоны
        /// (1120-PZIA-22104 = ADR + AD3 + HLB + …_main + …_reserve). План (`ScadaPouObjectService`):
        /// merged-группа на классификатор, нарезка POU по ключу (не по «марок на POU»), порядок —
        /// подстроки марок через «;» (совпавшие вперёд, остальные в порядке таблицы), пустое значение
        /// не объединяется, включение проверяется по строке (выключенное правило = поведение 1.76).
        /// Сборка (`ScadaPouFileBuilder`): сегменты строятся по СВОИМ шаблонам (блоки/графика/подписи/
        /// карточки кэшируются на шаблон), раскладка курсором по фактическим габаритам (горизонтально/
        /// вертикально/сетка), страница растёт под раскладку, имя файла
        /// «Контроллер_Объединенные_Классификатор_N.xml», имя POU по умолчанию — ключ объединения,
        /// новые токены `{Ключ}`/`{Классификатор}`, предупреждение при карточках больше «Шага ID».
        /// Смоук-тест 60.
        public const string Version = "1.77";
    }
}
