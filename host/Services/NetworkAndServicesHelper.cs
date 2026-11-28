using RaycastPersonal.Models;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

public static class NetworkAndServicesHelper
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static string? _cachedPublicIp;
    private static DateTime _publicIpFetchedUtc = DateTime.MinValue;

    public static (List<NetworkPortDto> Ports, List<NetworkInterfaceDto> Interfaces) GetNetworkOverview()
    {
        var interfaces = new List<NetworkInterfaceDto>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var ipProps = ni.GetIPProperties();
                var ipv4 = ipProps.UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(ipv4) && ni.OperationalStatus != OperationalStatus.Up) continue;
                var macBytes = ni.GetPhysicalAddress().GetAddressBytes();
                var mac = macBytes.Length > 0 ? string.Join(":", macBytes.Select(b => b.ToString("X2"))) : "";
                interfaces.Add(new NetworkInterfaceDto
                {
                    Name = ni.Name,
                    Description = ni.Description,
                    Type = ni.NetworkInterfaceType.ToString(),
                    Status = ni.OperationalStatus.ToString(),
                    Ipv4 = ipv4,
                    Mac = mac
                });
            }
        }
        catch { }

        var pidToName = new Dictionary<int, string>();
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try { pidToName[proc.Id] = proc.ProcessName; }
                catch { }
                finally { proc.Dispose(); }
            }
        }
        catch { }

        var ports = new List<NetworkPortDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "netstat.exe",
                Arguments = "-ano",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p != null)
            {
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);
                foreach (var rawLine in output.Split('\n'))
                {
                    var line = rawLine.Trim();
                    if (!line.StartsWith("TCP", StringComparison.OrdinalIgnoreCase) &&
                        !line.StartsWith("UDP", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var parts = Regex.Split(line, @"\s+");
                    if (parts.Length < 4) continue;
                    var proto = parts[0].ToUpperInvariant();
                    string localEndpoint = parts[1];
                    string state = proto == "TCP" && parts.Length >= 5 ? parts[3] : "LISTENING";
                    string pidStr = proto == "TCP" && parts.Length >= 5 ? parts[4] : parts[3];

                    if (proto == "TCP" && !string.Equals(state, "LISTENING", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!int.TryParse(pidStr, out var pid)) continue;
                    var lastColon = localEndpoint.LastIndexOf(':');
                    if (lastColon <= 0) continue;
                    var addr = localEndpoint[..lastColon].Trim('[', ']');
                    if (!int.TryParse(localEndpoint[(lastColon + 1)..], out var port) || port <= 0) continue;

                    var dedupeKey = $"{proto}:{port}:{pid}";
                    if (!seen.Add(dedupeKey)) continue;

                    ports.Add(new NetworkPortDto
                    {
                        Protocol = proto,
                        LocalAddress = addr,
                        LocalPort = port,
                        State = state,
                        Pid = pid,
                        ProcessName = pidToName.TryGetValue(pid, out var name) ? name : $"PID {pid}"
                    });
                }
            }
        }
        catch { }

        ports = ports.OrderBy(x => x.LocalPort).ThenBy(x => x.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();
        return (ports, interfaces);
    }

    public static async Task<string> GetPublicIpAsync()
    {
        if (!string.IsNullOrEmpty(_cachedPublicIp) && (DateTime.UtcNow - _publicIpFetchedUtc).TotalSeconds < 60)
            return _cachedPublicIp;
        try
        {
            var ip = (await Http.GetStringAsync("https://api.ipify.org")).Trim();
            if (!string.IsNullOrWhiteSpace(ip))
            {
                _cachedPublicIp = ip;
                _publicIpFetchedUtc = DateTime.UtcNow;
                return ip;
            }
        }
        catch { }
        return "";
    }

    public static async Task<List<WindowsServiceDto>> ListWindowsServicesAsync()
    {
        var list = new List<WindowsServiceDto>();
        try
        {
            const string script = "Get-Service | Sort-Object DisplayName | ForEach-Object { [PSCustomObject]@{ name=$_.Name; displayName=$_.DisplayName; status=$_.Status.ToString(); startType=$_.StartType.ToString() } } | ConvertTo-Json -Compress";
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return list;
            var json = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (!string.IsNullOrWhiteSpace(json))
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var parsed = JsonSerializer.Deserialize<List<WindowsServiceDto>>(json, opts);
                if (parsed != null) list = parsed;
            }
        }
        catch { }
        return list;
    }

    public static (bool Ok, string Message) ControlWindowsService(string serviceName, string action)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return (false, "Invalid service name");
        var safeName = serviceName.Replace("'", "''");
        var cmd = action.ToLowerInvariant() switch
        {
            "start" => $"Start-Service -Name '{safeName}'",
            "stop" => $"Stop-Service -Name '{safeName}' -Force",
            "restart" => $"Restart-Service -Name '{safeName}' -Force",
            _ => ""
        };
        if (string.IsNullOrEmpty(cmd))
            return (false, $"Unknown action: {action}");

        try
        {
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(cmd));
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (p == null) return (false, "Could not launch service command");
            p.WaitForExit(10000);
            return p.ExitCode == 0
                ? (true, $"{char.ToUpper(action[0])}{action[1..]}ed service '{serviceName}'")
                : (false, $"Failed to {action} service '{serviceName}'");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
