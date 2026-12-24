using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace IO_PJT.Services
{
    /// <summary>F164: разбор/сборка упакованного значения <c>IsaCard/@INITIALVALUE</c> в XML
    /// тех. объектов SCADA. Формат — список значений через запятую в порядке полей типа блока
    /// (каталог TACSfbl): <c>N(значение)</c> — повтор, <c>(a,b)</c> — структура (например
    /// <c>3((FALSE,T#0ms))</c> для трёх полей типа T_out). Правка точечная: меняются только
    /// значения целевых полей, остальные узлы сохраняются как были; повтор <c>4(0.0)</c> при
    /// правке внутри разворачивается в отдельные значения, повторная упаковка (как пишет SCADA)
    /// выполняется только для изменённого значения.</summary>
    public sealed class ScadaIsaInitValue
    {
        private List<IvNode> _items = new();
        private bool _dirty;

        private ScadaIsaInitValue() { }

        /// <summary>Число полей (скалярных позиций), которые покрывает значение.</summary>
        public int FieldCount
        {
            get
            {
                int n = 0;
                foreach (var item in _items) n += item.Count;
                return n;
            }
        }

        /// <summary>Пустое значение (у части карт INITIALVALUE="").</summary>
        public bool IsEmpty => _items.Count == 0;

        /// <summary>Разобрать строку; пустая строка — пустое значение. Исключение — битый формат.</summary>
        public static ScadaIsaInitValue Parse(string? text)
        {
            if (!TryParse(text, out var value, out string? error))
                throw new FormatException(error ?? "не удалось разобрать INITIALVALUE");
            return value;
        }

        /// <summary>Мягкий разбор (ошибка — в <paramref name="error"/>, значение пустое).</summary>
        public static bool TryParse(string? text, out ScadaIsaInitValue value, out string? error)
        {
            string s = text ?? "";
            int pos = 0;
            try
            {
                var items = ParseList(s, ref pos, false);
                SkipSpace(s, ref pos);
                if (pos < s.Length)
                    throw new FormatException($"лишние символы с позиции {pos}: «{s[pos..]}»");
                value = new ScadaIsaInitValue { _items = items };
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                value = new ScadaIsaInitValue();
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Строка значения (меняется только при правках; иначе — как в исходном файле).</summary>
        public string Render()
        {
            var items = _dirty ? CompactedCopy() : _items;
            var sb = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(items[i].Render());
            }
            return sb.ToString();
        }

        public override string ToString() => Render();

        /// <summary>Сырое значение поля по индексу (null — индекс вне значения).</summary>
        public string? GetRaw(int index)
        {
            int idx = 0;
            foreach (var node in _items)
            {
                if (index >= idx && index < idx + node.Count)
                    return TryGetIn(node, index - idx, out string? text) ? text : null;
                idx += node.Count;
            }
            return null;
        }

        /// <summary>Записать значение поля по индексу (правка только целевого скалярного поля).
        /// false — поле внутри структуры/индекс вне значения (текст ошибки в <paramref name="error"/>).</summary>
        public bool TrySetRaw(int index, string text, out string? error)
        {
            if (!TrySetIn(_items, 0, 0, index, text, out error)) return false;
            _dirty = true;
            return true;
        }

        // ==================== грамматика ====================

        private static List<IvNode> ParseList(string s, ref int pos, bool insideParen)
        {
            var list = new List<IvNode>();
            while (true)
            {
                SkipSpace(s, ref pos);
                if (pos >= s.Length)
                {
                    if (insideParen) throw new FormatException("не закрыта скобка группы");
                    return list;
                }
                if (s[pos] == ')')
                {
                    if (!insideParen) throw new FormatException("лишняя закрывающая скобка");
                    pos++;
                    return list;
                }
                int start = pos;
                while (pos < s.Length && s[pos] != ',' && s[pos] != '(' && s[pos] != ')') pos++;
                string prefix = s[start..pos].Trim();
                if (pos < s.Length && s[pos] == '(')
                {
                    pos++;
                    var inner = ParseList(s, ref pos, true);
                    if (prefix.Length == 0)
                        list.Add(new IvTuple(inner));
                    else if (IsDigits(prefix))
                        list.Add(new IvRepeat(int.Parse(prefix, CultureInfo.InvariantCulture), inner));
                    else
                        throw new FormatException($"неизвестный префикс группы «{prefix}»");
                }
                else if (prefix.Length > 0)
                {
                    list.Add(new IvScalar(prefix));
                }
                else if (pos < s.Length && s[pos] == ',')
                {
                    pos++; // пустой элемент между запятыми — пропуск
                    continue;
                }
                else
                {
                    throw new FormatException("пустое значение");
                }
                SkipSpace(s, ref pos);
                if (pos < s.Length && s[pos] == ',') { pos++; continue; }
                if (pos < s.Length && s[pos] == ')')
                {
                    if (!insideParen) throw new FormatException("лишняя закрывающая скобка");
                    pos++;
                    return list;
                }
                if (pos >= s.Length)
                {
                    if (insideParen) throw new FormatException("не закрыта скобка группы");
                    return list;
                }
            }
        }

        private static void SkipSpace(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        }

        private static bool IsDigits(string s)
        {
            if (s.Length == 0) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return true;
        }

        // ==================== доступ к полям ====================

        private static bool TryGetIn(IvNode node, int rel, out string? text)
        {
            text = null;
            switch (node)
            {
                case IvScalar s:
                    if (rel != 0) return false;
                    text = s.Text;
                    return true;
                case IvTuple t:
                    foreach (var item in t.Items)
                    {
                        if (rel < item.Count) return TryGetIn(item, rel, out text);
                        rel -= item.Count;
                    }
                    return false;
                case IvRepeat r:
                    int per = r.Times == 0 ? 0 : r.Count / r.Times;
                    if (per <= 0) return false;
                    int off = rel % per;
                    foreach (var item in r.Items)
                    {
                        if (off < item.Count) return TryGetIn(item, off, out text);
                        off -= item.Count;
                    }
                    return false;
                default:
                    return false;
            }
        }

        private static bool TrySetIn(List<IvNode> list, int fromIndex, int startPos, int target,
            string text, out string? error)
        {
            error = null;
            int idx = startPos;
            for (int i = fromIndex; i < list.Count; i++)
            {
                var node = list[i];
                int cnt = node.Count;
                if (target < idx) break;
                if (target < idx + cnt)
                {
                    if (node is IvScalar s)
                    {
                        s.Text = text;
                        return true;
                    }
                    if (node is IvTuple)
                    {
                        error = "поле входит в структуру (кортеж) — запись не поддерживается";
                        return false;
                    }
                    if (node is IvRepeat rep)
                    {
                        var expanded = new List<IvNode>();
                        for (int k = 0; k < rep.Times; k++)
                            foreach (var item in rep.Items) expanded.Add(CloneNode(item));
                        list.RemoveAt(i);
                        list.InsertRange(i, expanded);
                        return TrySetIn(list, i, idx, target, text, out error);
                    }
                    error = "неизвестный узел значения";
                    return false;
                }
                idx += cnt;
            }
            error = "индекс поля вне значения INITIALVALUE";
            return false;
        }

        private static IvNode CloneNode(IvNode node) => node switch
        {
            IvScalar s => new IvScalar(s.Text),
            IvTuple t => new IvTuple(CloneList(t.Items)),
            IvRepeat r => new IvRepeat(r.Times, CloneList(r.Items)),
            _ => node
        };

        private static List<IvNode> CloneList(List<IvNode> items)
        {
            var list = new List<IvNode>(items.Count);
            foreach (var item in items) list.Add(CloneNode(item));
            return list;
        }

        // ==================== упаковка повторов ====================

        private List<IvNode> CompactedCopy() => CompactList(_items);

        private static List<IvNode> CompactList(List<IvNode> items)
        {
            var nodes = new List<IvNode>(items.Count);
            foreach (var item in items)
            {
                nodes.Add(item switch
                {
                    IvRepeat r => new IvRepeat(r.Times, CompactList(r.Items)),
                    IvTuple t => new IvTuple(CompactList(t.Items)),
                    _ => item
                });
            }
            var result = new List<IvNode>(nodes.Count);
            for (int i = 0; i < nodes.Count;)
            {
                var cur = nodes[i];
                int k = 1;
                while (i + k < nodes.Count && nodes[i + k].Render() == cur.Render()) k++;
                if (k > 1)
                {
                    result.Add(cur is IvRepeat rep
                        ? new IvRepeat(rep.Times * k, rep.Items)
                        : new IvRepeat(k, new List<IvNode> { cur }));
                }
                else result.Add(cur);
                i += k;
            }
            return result;
        }

        // ==================== узлы ====================

        private abstract class IvNode
        {
            public abstract int Count { get; }
            public abstract string Render();
        }

        private sealed class IvScalar : IvNode
        {
            public string Text;
            public IvScalar(string text) => Text = text;
            public override int Count => 1;
            public override string Render() => Text;
        }

        private sealed class IvTuple : IvNode
        {
            public readonly List<IvNode> Items;
            public IvTuple(List<IvNode> items) => Items = items;

            public override int Count
            {
                get
                {
                    int n = 0;
                    foreach (var item in Items) n += item.Count;
                    return n;
                }
            }

            public override string Render()
            {
                var sb = new StringBuilder("(");
                for (int i = 0; i < Items.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Items[i].Render());
                }
                return sb.Append(')').ToString();
            }
        }

        private sealed class IvRepeat : IvNode
        {
            public readonly int Times;
            public readonly List<IvNode> Items;

            public IvRepeat(int times, List<IvNode> items)
            {
                Times = times;
                Items = items;
            }

            public override int Count
            {
                get
                {
                    int n = 0;
                    foreach (var item in Items) n += item.Count;
                    return n * Times;
                }
            }

            public override string Render()
            {
                var sb = new StringBuilder();
                sb.Append(Times.ToString(CultureInfo.InvariantCulture)).Append('(');
                for (int i = 0; i < Items.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(Items[i].Render());
                }
                return sb.Append(')').ToString();
            }
        }
    }
}

