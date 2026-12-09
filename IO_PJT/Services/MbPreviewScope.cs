using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>F137: выбор области генерации для предпросмотра POU по строке превью —
    /// пакет целиком или одна data-привязка. Чистые функции над планом (ни БД, ни
    /// генераторов): покрываются смоук-проверками. Предпросмотр НЕ сохраняет XML:
    /// он пересчитывается теми же сервисами, что экспорт (WriteProtocolSplit/WriteMulti).</summary>
    public static class MbPreviewScope
    {
        /// <summary>F68: data-цепочки строятся ТОЛЬКО от main-пакета — резервный блок
        /// попадает в цепочку источником нижней половины (ReserveTwin). Для reserve-пакета
        /// возвращается его main-twin из плана (иначе WriteMulti пакет отбросит и
        /// предпросмотр окажется пустым); нет twin — сам пакет.</summary>
        public static MbPacketPlan? MainPacketOf(MbPacketPlan? packet, IEnumerable<MbPacketPlan>? packets)
        {
            if (packet == null) return null;
            if (!packet.IsReserve) return packet;
            foreach (var p in packets ?? Enumerable.Empty<MbPacketPlan>())
                if (p != null && !p.IsReserve && ReferenceEquals(p.ReserveTwin, packet))
                    return p;
            return packet;
        }

        /// <summary>F68: main-пакет привязки (её пакет — reserve → берётся main-twin).</summary>
        public static MbPacketPlan? MainPacketOf(MbBinding? binding, IEnumerable<MbPacketPlan>? packets) =>
            binding == null ? null : MainPacketOf(binding.Packet, packets);

        /// <summary>F137: копия пакета для предпросмотра (исходный пакет плана не меняется):
        /// переносятся адресация/входы/имя блока/привязки/колонки и связь резерва (F68) —
        /// ровно те поля, которые читают генераторы.</summary>
        public static MbPacketPlan ClonePacket(MbPacketPlan p)
        {
            var c = new MbPacketPlan
            {
                No = p.No, Station = p.Station, Controller = p.Controller,
                Ip1 = p.Ip1, Ip2 = p.Ip2, Ip3 = p.Ip3, Ip4 = p.Ip4, Port = p.Port,
                SlaveId = p.SlaveId, Protocol = p.Protocol,
                IsReserve = p.IsReserve, ReserveTwin = p.ReserveTwin, BitOffset = p.BitOffset,
                FuncCode = p.FuncCode, Address = p.Address, AddressInput = p.AddressInput,
                Count = p.Count, TimeoutMs = p.TimeoutMs, MasterName = p.MasterName,
                FirstTag = p.FirstTag, NameRenamed = p.NameRenamed,
                ColumnValues = new Dictionary<string, string>(p.ColumnValues, StringComparer.OrdinalIgnoreCase)
            };
            c.Tags.AddRange(p.Tags);
            c.Bindings.AddRange(p.Bindings);
            return c;
        }

        /// <summary>F137: пакет, зауженный до ОДНОЙ привязки — предпросмотр цепочки
        /// выбранного поля data (мастер-блок при этом генерируется по тому же main-пакету,
        /// поэтому имя блока/DataOut[i] совпадают с экспортом).</summary>
        public static MbPacketPlan ScopeToBinding(MbBinding binding, IEnumerable<MbPacketPlan>? packets)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            var main = MainPacketOf(binding, packets) ?? binding.Packet;
            var scope = main != null ? ClonePacket(main) : new MbPacketPlan();
            scope.Bindings.Clear();
            scope.Bindings.Add(binding);
            return scope;
        }

        /// <summary>F137: заголовок окна для пакета — «пакет №4, станция СТ1, блок MB_TCP_MASTER_4_4,
        /// шаблон MODBUS_TCP» (пустые части опускаются).</summary>
        public static string TitleForPacket(MbPacketPlan p, string? templateName = null)
        {
            var sb = new StringBuilder($"пакет №{p.No}");
            string st = (p.Station ?? "").Trim();
            if (st.Length > 0) sb.Append($", станция {st}");
            string ctrl = (p.Controller ?? "").Trim();
            if (ctrl.Length > 0) sb.Append($", контроллер {ctrl}");
            if (p.IsReserve) sb.Append(" (резерв)");
            string block = (p.MasterName ?? "").Trim();
            if (block.Length > 0) sb.Append($", блок {block}");
            string tpl = (templateName ?? "").Trim();
            if (tpl.Length > 0) sb.Append($", шаблон {tpl}");
            return sb.ToString();
        }

        /// <summary>F137: заголовок окна для одной data-привязки — «привязка 1130-MXA-01301A
        /// (Typno T_AI), MB_TCP_MASTER_4_4.DataOut[3], шаблон DATA_AI».</summary>
        public static string TitleForBinding(MbBinding b, string? templateName = null)
        {
            string tag = (b.Tag ?? "").Trim();
            var sb = new StringBuilder("привязка " + (tag.Length > 0 ? tag : "без тега"));
            string typno = (b.Typno ?? "").Trim();
            if (typno.Length > 0) sb.Append($" (Typno {typno})");
            string expr = (b.DataOutExpr ?? "").Trim();
            if (expr.Length > 0) sb.Append($", {expr}");
            string tpl = (templateName ?? "").Trim();
            if (tpl.Length > 0) sb.Append($", шаблон {tpl}");
            return sb.ToString();
        }

        /// <summary>F137: строка «что показано» для пакета: адресация/функция/счётчики —
        /// чтобы предпросмотр не читался без контекста.</summary>
        public static string SummaryForPacket(MbPacketPlan p, string? templateName = null)
        {
            var sb = new StringBuilder();
            string st = (p.Station ?? "").Trim(), ctrl = (p.Controller ?? "").Trim();
            sb.Append(ctrl.Length > 0 ? ctrl : "без контроллера");
            if (st.Length > 0) sb.Append('/').Append(st);
            sb.Append($" · {p.Protocol} {p.Endpoint} · SlaveId {p.SlaveId} · FC{p.FuncCode} · " +
                      $"адрес {p.Address} · Count {p.Count} · таймаут {p.TimeoutMs} мс");
            sb.Append($" · привязок {p.Bindings.Count}");
            string tpl = (templateName ?? "").Trim();
            sb.Append(tpl.Length > 0 ? $" · шаблон {tpl}" : " · шаблон протокола (по настройке)");
            if (p.IsReserve) sb.Append(" · резервный пакет (main-twin)");
            return sb.ToString();
        }

        /// <summary>F137: строка «что показано» для одной data-привязки: тег/Typno/тип/
        /// направление/путь привязки — по ним видно, какие значения подставлены.</summary>
        public static string SummaryForBinding(MbBinding b, string? templateName = null)
        {
            var sb = new StringBuilder();
            string tag = (b.Tag ?? "").Trim();
            sb.Append(tag.Length > 0 ? tag : "без тега");
            string typno = (b.Typno ?? "").Trim();
            sb.Append($" · Typno {(typno.Length > 0 ? typno : "не задан")}");
            string dt = (b.DataType ?? "").Trim();
            if (dt.Length > 0) sb.Append($" · {dt}");
            sb.Append($" · {b.Direction} · ширина {b.Width}");
            string expr = (b.DataOutExpr ?? "").Trim();
            if (expr.Length > 0) sb.Append($" · {expr}");
            string tpl = (templateName ?? "").Trim();
            if (tpl.Length > 0) sb.Append($" · шаблон {tpl}");
            var st = b.Packet != null ? (b.Packet.Station ?? "").Trim() : "";
            if (st.Length > 0) sb.Append($" · станция {st}");
            sb.Append(" · пакет заужен до этой привязки");
            return sb.ToString();
        }
    }
}
