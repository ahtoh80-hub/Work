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
        public const string Version = "1.13";
    }
}
