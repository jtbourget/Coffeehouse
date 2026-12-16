using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Graphics;

namespace Coffeehouse.Models
{
    /// <summary>
    /// Presentation model for a ballot measure/referendum with interactive vote selection states.
    /// </summary>
    public class ReferendumDisplay : INotifyPropertyChanged
    {
        public Referendum Referendum { get; set; } = new();

        public int Id => Referendum.Id;
        public int ElectionId => Referendum.ElectionId;
        public string Title => Referendum.Title;
        public string Description => Referendum.Description;
        public string OcdId => Referendum.OcdId;
        public bool HasSource => !string.IsNullOrWhiteSpace(Referendum.SourceUrl);

        private string? _selectedStance;
        /// <summary>
        /// Gets or sets the user's vote stance: "YES", "NO", or null (unvoted).
        /// </summary>
        public string? SelectedStance
        {
            get => _selectedStance;
            set
            {
                if (_selectedStance != value)
                {
                    _selectedStance = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsYesSelected));
                    OnPropertyChanged(nameof(IsNoSelected));
                    OnPropertyChanged(nameof(HasSelection));
                    OnPropertyChanged(nameof(YesButtonBackground));
                    OnPropertyChanged(nameof(YesButtonTextColor));
                    OnPropertyChanged(nameof(YesBorderColor));
                    OnPropertyChanged(nameof(NoButtonBackground));
                    OnPropertyChanged(nameof(NoButtonTextColor));
                    OnPropertyChanged(nameof(NoBorderColor));
                    OnPropertyChanged(nameof(StatusText));
                    OnPropertyChanged(nameof(StatusTextColor));
                    OnPropertyChanged(nameof(CardBorderColor));
                }
            }
        }

        public bool IsYesSelected => string.Equals(_selectedStance, "YES", StringComparison.OrdinalIgnoreCase);
        public bool IsNoSelected => string.Equals(_selectedStance, "NO", StringComparison.OrdinalIgnoreCase);
        public bool HasSelection => !string.IsNullOrEmpty(_selectedStance);

        public Color YesButtonBackground => IsYesSelected ? Color.FromArgb("#2E7D32") : Colors.Transparent;
        public Color YesButtonTextColor => IsYesSelected ? Colors.White : Color.FromArgb("#2E7D32");
        public Color YesBorderColor => Color.FromArgb("#2E7D32");

        public Color NoButtonBackground => IsNoSelected ? Color.FromArgb("#C62828") : Colors.Transparent;
        public Color NoButtonTextColor => IsNoSelected ? Colors.White : Color.FromArgb("#C62828");
        public Color NoBorderColor => Color.FromArgb("#C62828");

        public Color CardBorderColor => IsYesSelected 
            ? Color.FromArgb("#2E7D32") 
            : IsNoSelected 
                ? Color.FromArgb("#C62828") 
                : Color.FromArgb("#E0E0E0");

        public string StatusText => SelectedStance switch
        {
            "YES" => "✓ Your Stance: VOTE YES / FOR",
            "NO" => "✕ Your Stance: VOTE NO / AGAINST",
            _ => "Tap below to record your vote"
        };

        public Color StatusTextColor => SelectedStance switch
        {
            "YES" => Color.FromArgb("#2E7D32"),
            "NO" => Color.FromArgb("#C62828"),
            _ => Colors.Gray
        };

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
