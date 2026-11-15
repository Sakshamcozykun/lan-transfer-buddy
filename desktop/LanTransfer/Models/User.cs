using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LanTransfer.Models
{
    /// <summary>
    /// Represents a discovered peer on the local network.
    /// Implements INotifyPropertyChanged for WPF data binding.
    /// </summary>
    public class User : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        private string _ipAddress = string.Empty;
        private int _listeningPort;
        private Guid _uniqueSessionId;
        private DateTime _lastSeen;

        /// <summary>User's chosen display name.</summary>
        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); }
        }

        /// <summary>IPv4 address of the peer.</summary>
        public string IpAddress
        {
            get => _ipAddress;
            set { _ipAddress = value; OnPropertyChanged(); }
        }

        /// <summary>TCP port the peer listens on for control messages.</summary>
        public int ListeningPort
        {
            get => _listeningPort;
            set { _listeningPort = value; OnPropertyChanged(); }
        }

        /// <summary>Unique session GUID to distinguish relaunches of the same user.</summary>
        public Guid UniqueSessionId
        {
            get => _uniqueSessionId;
            set { _uniqueSessionId = value; OnPropertyChanged(); }
        }

        /// <summary>Timestamp of the last received heartbeat from this peer.</summary>
        public DateTime LastSeen
        {
            get => _lastSeen;
            set { _lastSeen = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public override string ToString() => $"{Name} ({IpAddress})";
    }
}
