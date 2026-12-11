using System;
using System.Collections.Generic;
using System.Linq;
using IO_PJT.Models;

namespace IO_PJT.Services
{
    /// <summary>
    /// F147: применение сопоставленных переименований тегов (окно анализа и авторежим).
    /// Склейка выполняется репозиторием (одна транзакция, сохранение ID старой строки);
    /// сервис отбирает пригодные пары и пишет журнал.
    /// </summary>
    public sealed class TagRenameService
    {
        private readonly IIOListRepository _repo;
        private readonly IEventLogger _log;

        public TagRenameService(IIOListRepository repo, IEventLogger log)
        {
            _repo = repo;
            _log = log;
        }

        /// <summary>Применить выбранные пары к таблице данных (окно анализа F147). Пары с конфликтом
        /// пропускаются. mappedColumns — поля, переносимые из новой строки в старую (null — все).</summary>
        public TagRenameApplyResult Apply(IReadOnlyList<TagRenameCandidate> candidates,
            IReadOnlySet<string>? mappedColumns)
        {
            var result = new TagRenameApplyResult();
            if (candidates == null || candidates.Count == 0) return result;

            var applicable = candidates.Where(c => c != null && c.CanApply).ToList();
            int conflicted = candidates.Count - applicable.Count;
            if (applicable.Count == 0)
            {
                result.Skipped = conflicted;
                foreach (var c in candidates.Where(c => c != null && !c.CanApply))
                    result.Details.Add((c.NewTag, c.Conflict ?? "пара неприменима"));
                _log.Warn($"F147: применять нечего — все пары с конфликтом: {conflicted}");
                return result;
            }

            _log.Info($"F147: применение переименований из окна анализа — пар: {applicable.Count}" +
                      (conflicted > 0 ? $" (с конфликтом пропущено: {conflicted})" : ""));
            var applied = _repo.MergeRenamedTags(applicable.Select(c => c.ToPair()).ToList(), mappedColumns);
            applied.Skipped += conflicted;
            return applied;
        }
    }
}
