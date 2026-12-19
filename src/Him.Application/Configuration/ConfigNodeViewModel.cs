using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Him.Application.Configuration
{
    public abstract partial class ConfigNodeViewModel : ObservableObject
    {
        public abstract string TypeLabel { get; }

        public abstract string NodeId { get; }

        public abstract string NodeName { get; }

        public ConfigNodeViewModel? Parent { get; internal set; }

        [ObservableProperty]
        private bool isSelected;

        [ObservableProperty]
        private bool isVisible = true;

        [ObservableProperty]
        private bool isExpanded = true;

        public event Action<ConfigNodeViewModel>? SelectionRequested;

        partial void OnIsSelectedChanged(bool value)
        {
            if (value)
            {
                SelectionRequested?.Invoke(this);
            }
        }

        public abstract bool Matches(string query);

        protected abstract IEnumerable<ConfigNodeViewModel> EnumerateChildren();

        public bool ApplyFilter(string? query, bool ancestorMatched = false)
        {
            var text = query?.Trim() ?? string.Empty;
            if (text.Length == 0)
            {
                IsVisible = true;
                foreach (var child in EnumerateChildren())
                {
                    child.ApplyFilter(text, true);
                }

                return true;
            }

            var selfMatch = ancestorMatched || Matches(text);
            var anyChild = false;
            foreach (var child in EnumerateChildren())
            {
                if (child.ApplyFilter(text, selfMatch))
                {
                    anyChild = true;
                }
            }

            IsVisible = selfMatch || anyChild;
            return IsVisible;
        }

        protected static bool Contains(string? value, string query)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
