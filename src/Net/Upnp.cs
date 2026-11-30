using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace McHost;

/// <summary>
/// Minimal UPnP Internet Gateway Device client: finds the router and asks it to forward a port
/// to this PC, so friends can connect without logging into the router.
/// </summary>
public sealed class UpnpClient
{
    public string ControlUrl { get; private set; }
    public string ServiceType { get; private set; }
    public string LocalIp { get; private set; }
    public string RouterName { get; private set; }

    public static async Task<UpnpClient> DiscoverAsync(TimeSpan timeout)
    {
        var locations = new HashSet<string>();
        string[] targets =
        {
            "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
            "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
            "urn:schemas-upnp-org:service:WANIPConnection:1",
            "urn:schemas-upnp-org:service:WANIPConnection:2",
            "urn:schemas-upnp-org:service:WANPPPConnection:1",
        };
        foreach (var local in LocalIPv4s())
        {
            try
            {
                using var udp = new UdpClient(new IPEndPoint(IPAddress.Parse(local), 0));
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 4);
                var ep = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                foreach (var st in targets)
                {
                    string req = "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nST: " + st + "\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\n\r\n";
                    var bytes = Encoding.ASCII.GetBytes(req);
                    await udp.SendAsync(bytes, bytes.Length, ep);
                }
                var until = DateTime.UtcNow + timeout;
                while (DateTime.UtcNow < until)
                {
                    using var cts = new CancellationTokenSource(until - DateTime.UtcNow);
                    try
                    {
                        var r = await udp.ReceiveAsync(cts.Token);
                        var text = Encoding.ASCII.GetString(r.Buffer);
                        var m = Regex.Match(text, @"(?im)^location:\s*(\S+)");
                        if (m.Success) locations.Add(m.Groups[1].Value.Trim());
                    }
                    catch (OperationCanceledException) { break; }
                }
            }
            catch (Exception ex) { Log.Warn($"SSDP on {local}: {ex.Message}"); }
            if (locations.Count > 0) break;
        }
        foreach (var loc in locations)
        {
            try
            {
                var c = await FromDescriptionAsync(loc);
                if (c != null) return c;
            }
            catch (Exception ex) { Log.Warn($"UPnP description {loc}: {ex.Message}"); }
        }
        return null;
    }

    static async Task<UpnpClient> FromDescriptionAsync(string location)
    {
        string xml = await Util.GetStringAsync(location, default, 6);
        var doc = XDocument.Parse(xml);
        XNamespace ns = doc.Root!.GetDefaultNamespace();
        string baseUrl = doc.Root.Element(ns + "URLBase")?.Value;
        var loc = new Uri(location);
        Uri root = !string.IsNullOrWhiteSpace(baseUrl) ? new Uri(baseUrl) : new Uri($"{loc.Scheme}://{loc.Authority}/");
        foreach (var svc in doc.Descendants(ns + "service"))
        {
            string type = svc.Element(ns + "serviceType")?.Value ?? "";
            if (!type.Contains("WANIPConnection") && !type.Contains("WANPPPConnection")) continue;
            string ctrl = svc.Element(ns + "controlURL")?.Value;
            if (string.IsNullOrEmpty(ctrl)) continue;
            var client = new UpnpClient
            {
                ServiceType = type,
                ControlUrl = new Uri(root, ctrl).ToString(),
                RouterName = doc.Descendants(ns + "friendlyName").FirstOrDefault()?.Value ?? doc.Descendants(ns + "modelName").FirstOrDefault()?.Value,
                LocalIp = LocalIpFor(loc.Host),
            };
            return client;
        }
        return null;
    }

    public static string LocalIpFor(string remoteHost)
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(remoteHost, 1900);
            return ((IPEndPoint)s.LocalEndPoint!).Address.ToString();
        }
        catch { return LocalIPv4s().FirstOrDefault(); }
    }

    public static List<string> LocalIPv4s()
    {
        var list = new List<string>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                var props = ni.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.")) continue;
                    if (hasGateway) list.Insert(0, ip); else list.Add(ip);
                }
            }
        }
        catch { }
        return list.Distinct().ToList();
    }

    async Task<XDocument> SoapAsync(string action, string body)
    {
        string envelope =
            "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
            $"<s:Body><u:{action} xmlns:u=\"{ServiceType}\">{body}</u:{action}></s:Body></s:Envelope>";
        using var req = new HttpRequestMessage(HttpMethod.Post, ControlUrl)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "text/xml"),
        };
        req.Headers.TryAddWithoutValidation("SOAPAction", $"\"{ServiceType}#{action}\"");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var res = await Util.Http.SendAsync(req, cts.Token);
        string text = await res.Content.ReadAsStringAsync(cts.Token);
        if (!res.IsSuccessStatusCode)
        {
            var desc = Regex.Match(text, "<errorDescription>(.*?)</errorDescription>");
            var code = Regex.Match(text, "<errorCode>(.*?)</errorCode>");
            throw new UserException($"Router refused ({(code.Success ? code.Groups[1].Value : ((int)res.StatusCode).ToString())}{(desc.Success ? ": " + desc.Groups[1].Value : "")})");
        }
        return XDocument.Parse(text);
    }

    public async Task<string> GetExternalIpAsync()
    {
        var doc = await SoapAsync("GetExternalIPAddress", "");
        return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "NewExternalIPAddress")?.Value;
    }

    public async Task AddPortMappingAsync(int externalPort, int internalPort, string protocol, string description)
    {
        string body =
            "<NewRemoteHost></NewRemoteHost>" +
            $"<NewExternalPort>{externalPort}</NewExternalPort><NewProtocol>{protocol}</NewProtocol>" +
            $"<NewInternalPort>{internalPort}</NewInternalPort><NewInternalClient>{LocalIp}</NewInternalClient>" +
            $"<NewEnabled>1</NewEnabled><NewPortMappingDescription>{System.Security.SecurityElement.Escape(description)}</NewPortMappingDescription>" +
            "<NewLeaseDuration>0</NewLeaseDuration>";
        try
        {
            await SoapAsync("AddPortMapping", body);
        }
        catch (UserException ex) when (ex.Message.Contains("725"))
        {
            // OnlyPermanentLeasesSupported / some routers want a lease time
            await SoapAsync("AddPortMapping", body.Replace("<NewLeaseDuration>0</NewLeaseDuration>", "<NewLeaseDuration>604800</NewLeaseDuration>"));
        }
    }

    public async Task DeletePortMappingAsync(int port, string protocol)
    {
        await SoapAsync("DeletePortMapping", $"<NewRemoteHost></NewRemoteHost><NewExternalPort>{port}</NewExternalPort><NewProtocol>{protocol}</NewProtocol>");
    }

    public async Task<string> GetMappingClientAsync(int port, string protocol)
    {
        try
        {
            var doc = await SoapAsync("GetSpecificPortMappingEntry", $"<NewRemoteHost></NewRemoteHost><NewExternalPort>{port}</NewExternalPort><NewProtocol>{protocol}</NewProtocol>");
            return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "NewInternalClient")?.Value;
        }
        catch { return null; }
    }
}
