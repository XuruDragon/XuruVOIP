using XuruVoipClient.Models;

namespace XuruVoipClient.Controllers;

/// <summary>Sends the local position to the position server (implemented by PositionWebSocketService).</summary>
public interface IPositionSender
{
    Task SendPositionAsync(PlayerPosition pos);
    Task SendPositionClearAsync();
}
