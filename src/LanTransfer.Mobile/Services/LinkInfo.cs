namespace LanTransfer.Mobile.Services;

/// <summary>
/// Snapshot of the active network link shown in the UI's link chip and settings.
/// <see cref="Slow"/> marks a 2.4 GHz Wi-Fi link (the band that caps hotspot transfers),
/// <see cref="Fast"/> marks 5 GHz / 6 GHz / wired links.
/// </summary>
public sealed record LinkInfo(string Summary, string Hint, bool Slow, bool Fast);
