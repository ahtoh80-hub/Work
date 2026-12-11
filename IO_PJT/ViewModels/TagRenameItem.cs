using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using IO_PJT.Models;
using IO_PJT.Services;

namespace IO_PJT.ViewModels
{
    /// <summary>F147: строка окна анализа переименований — пара «удалённый → добавленный» с
    /// галочкой выбора. По умолчанию отмечены пригодные пары (без конфликта).</summary>
    public sealed class TagRenameItem : ViewModelBase
    {
        private bool _isSelected;

        public TagRenameItem(TagRenameCandidate candidate)
        {
            Candidate = candidate;
            _isSelected = candidate.CanApply;
        }

        /// <summary>Пара с процентом совпадения и отличиями по полям.</summary>
        public TagRenameCandidate Candidate { get; }

        /// <summary>Применить пару (галочка).</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => Set(ref _isSelected, value, nameof(IsSelected));
        }

        public bool CanApply => Candidate.CanApply;
        public string OldTag => Candidate.OldTag;
        public string NewTag => Candidate.NewTag;
        public int Percent => Candidate.Percent;
        public string PercentText => Candidate.PercentText;
        public string FieldsText => Candidate.FieldsText;
        public int TagSimilarity => Candidate.TagSimilarity;
        public string? System => Candidate.System;
        public string FlagText => Candidate.FlagText;
        public string DiffCountText => Candidate.DiffCountText;
        public string? Conflict => Candidate.Conflict;

        public override string ToString() => Candidate.ToString();
    }
}
