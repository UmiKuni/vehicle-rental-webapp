namespace CarRental.Modules.Notifications.Services;

public sealed class NotificationConnectionTracker
{
    private readonly object _lock = new();
    private readonly Dictionary<Guid, HashSet<string>> _connectionsByUser = [];

    public void AddConnection(Guid userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connectionsByUser.TryGetValue(userId, out var connections))
            {
                connections = [];
                _connectionsByUser.Add(userId, connections);
            }

            connections.Add(connectionId);
        }
    }

    public void RemoveConnection(Guid userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connectionsByUser.TryGetValue(userId, out var connections))
                return;

            connections.Remove(connectionId);
            if (connections.Count == 0)
                _connectionsByUser.Remove(userId);
        }
    }

    public bool HasConnections(Guid userId)
    {
        lock (_lock)
            return _connectionsByUser.TryGetValue(userId, out var connections) && connections.Count > 0;
    }
}
