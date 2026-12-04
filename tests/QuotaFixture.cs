using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace DavDisk
{
    // A minimal RFC 4331 server, independent from rclone's server implementation.
    internal sealed class QuotaFixture : IDisposable
    {
        private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly Task run;
        private volatile bool stopping;
        internal volatile string Properties = "<d:quota-used-bytes>137438953472</d:quota-used-bytes><d:quota-available-bytes>412316860416</d:quota-available-bytes>";
        internal string Address { get; private set; }
        internal QuotaFixture()
        {
            listener.Start(); Address = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
            run = RunAsync();
        }
        private async Task RunAsync()
        {
            while (!stopping)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (stopping) break; throw; }
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    StringBuilder headers = new StringBuilder(); byte[] one = new byte[1];
                    while (headers.Length < 16384 && !headers.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                    {
                        int n = await stream.ReadAsync(one, 0, 1).ConfigureAwait(false); if (n == 0) break; headers.Append((char)one[0]);
                    }
                    int length = 0;
                    foreach (string header in headers.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None))
                        if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(header.Substring(15).Trim(), out length);
                    if (length < 0 || length > 65536) throw new InvalidDataException("Unexpected fixture request size.");
                    byte[] request = new byte[length]; int offset = 0;
                    while (offset < length) { int n = await stream.ReadAsync(request, offset, length - offset).ConfigureAwait(false); if (n == 0) break; offset += n; }
                    string xml = "<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>/</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype>" + Properties + "</d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>";
                    byte[] body = Encoding.UTF8.GetBytes(xml);
                    byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 207 Multi-Status\r\nContent-Type: application/xml; charset=utf-8\r\nContent-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(response, 0, response.Length).ConfigureAwait(false);
                    await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
                }
            }
        }
        public void Dispose()
        {
            stopping = true; listener.Stop();
            if (!run.Wait(5000)) throw new TimeoutException("Quota fixture did not stop.");
        }
    }
}
