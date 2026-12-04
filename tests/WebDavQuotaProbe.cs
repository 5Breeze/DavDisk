using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace DavDisk
{
    // Read-only support diagnostic. Never print the URL, account, password or body.
    internal static class WebDavQuotaProbe
    {
        private static int Main(string[] args)
        {
            try { ProbeAsync(args[0]).GetAwaiter().GetResult(); return 0; }
            catch (Exception ex) { Console.WriteLine("Probe failed: " + ex.GetType().Name); return 1; }
        }
        private static async Task ProbeAsync(string expectedHost)
        {
            Settings settings = new SettingsStore(Path.Combine(SettingsStore.AppDirectory, "settings.json")).Load().Validate();
            Uri endpoint = new Uri(settings.ServerUrl);
            if (!string.Equals(endpoint.Host, expectedHost, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected server.");
            using (HttpClientHandler handler = new HttpClientHandler { AllowAutoRedirect = false, Credentials = new NetworkCredential(settings.Username, settings.Password) })
            using (HttpClient client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1024 * 1024 })
            using (HttpRequestMessage request = new HttpRequestMessage(new HttpMethod("PROPFIND"), endpoint))
            {
                request.Headers.Add("Depth", "0");
                request.Content = new StringContent("<d:propfind xmlns:d=\"DAV:\"><d:prop><d:quota-used-bytes/><d:quota-available-bytes/></d:prop></d:propfind>", Encoding.UTF8, "application/xml");
                using (HttpResponseMessage response = await client.SendAsync(request).ConfigureAwait(false))
                {
                    Console.WriteLine("HTTP " + (int)response.StatusCode);
                    if ((int)response.StatusCode != 207) return;
                    XDocument document;
                    using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 })) document = XDocument.Load(reader);
                    XNamespace dav = "DAV:";
                    foreach (string name in new[] { "quota-used-bytes", "quota-available-bytes" })
                    {
                        bool found = false;
                        foreach (XElement block in document.Descendants(dav + "propstat"))
                        {
                            XElement prop = block.Element(dav + "prop"); XElement value = prop == null ? null : prop.Element(dav + name);
                            if (value == null) continue;
                            string status = (string)block.Element(dav + "status") ?? "";
                            long bytes;
                            Console.WriteLine(name + ": " + (status.Contains(" 200 ") && long.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out bytes) && bytes >= 0 ? bytes.ToString(CultureInfo.InvariantCulture) : "not provided as a successful numeric property"));
                            found = true;
                        }
                        if (!found) Console.WriteLine(name + ": absent");
                    }
                }
            }
        }
    }
}
