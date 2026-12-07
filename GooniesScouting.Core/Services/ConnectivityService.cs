using System.Net.NetworkInformation;

namespace GooniesScouting.Core.Services;

public sealed class ConnectivityService : IDisposable
{
    public event EventHandler<bool>? ConnectivityChanged;

    public ConnectivityService()
    {
        try
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        }
        catch
        {
            // Some restricted platforms may not allow subscribing to NetworkChange; polling still works.
        }
    }

    public bool IsOnline
    {
        get
        {
            try
            {
                if (!NetworkInterface.GetIsNetworkAvailable())
                {
                    return false;
                }

                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }

                    if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    return true;
                }

                return false;
            }
            catch
            {
                return NetworkInterface.GetIsNetworkAvailable();
            }
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        ConnectivityChanged?.Invoke(this, e.IsAvailable && IsOnline);
    }

    public void Dispose()
    {
        try
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        }
        catch
        {
            // Ignore teardown errors.
        }
    }
}
