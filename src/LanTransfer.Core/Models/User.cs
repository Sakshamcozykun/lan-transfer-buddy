using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LanTransfer.Models
{
    /// <summary>
    /// Represents a discovered peer on the local network.
    /// Instances owned by the view model are mutated on the UI thread only.
    /// </summary>
    public class User : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        private string _ipAddress = string.Empty;
        private int _listeningPort;
        private Guid _uniqueSessionId;
        private DateTime _lastSeen;
        private bool _isSelected;

        /// <summary>User's chosen display name.</summary>
        public string Name
        {
            get => _name;
            set
            {
                if (_name == value) return;
                _name = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Initials));
            }
        }

        /// <summary>IPv4 address of the peer.</summary>
        public string IpAddress
        {
            get => _ipAddress;
            set { if (_ipAddress == value) return; _ipAddress = value; OnPropertyChanged(); }
        }

        /// <summary>TCP port the peer listens on for control messages.</summary>
        public int ListeningPort
        {
            get => _listeningPort;
            set { if (_listeningPort == value) return; _listeningPort = value; OnPropertyChanged(); }
        }

        /// <summary>Unique session GUID to distinguish relaunches of the same user.</summary>
        public Guid UniqueSessionId
        {
            get => _uniqueSessionId;
            set { _uniqueSessionId = value; OnPropertyChanged(); }
        }

        /// <summary>Timestamp of the last received heartbeat from this peer (UTC).</summary>
        public DateTime LastSeen
        {
            get => _lastSeen;
            set { _lastSeen = value; OnPropertyChanged(); }
        }

        /// <summary>UI-only selection flag so paired mobile / desktop lists can highlight the target.</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected == value) return; _isSelected = value; OnPropertyChanged(); }
        }

        /// <summary>Convenience label for mobile cards.</summary>
        public string AddressText => $"{IpAddress}:{ListeningPort}";

        /// <summary>One or two letters shown in the avatar circle.</summary>
        public string Initials
        {
            get
            {
                var parts = (_name ?? string.Empty).Split(
                    new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return "?";
                if (parts.Length == 1)
                    return parts[0].Length >= 2
                        ? parts[0].Substring(0, 2).ToUpperInvariant()
                        : parts[0].ToUpperInvariant();
                return (char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public override string ToString() => $"{Name} ({IpAddress}:{ListeningPort})";
    }
}
