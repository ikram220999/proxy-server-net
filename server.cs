//
// csc ws-server.cs
// ws-server.exe

using System;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

class Server {
    private static async Task SendWebSocketTextAsync(NetworkStream stream, string message) {
        // Server-to-client frames MUST NOT be masked (RFC6455).
        byte[] payload = Encoding.UTF8.GetBytes(message ?? "");
        int payloadLen = payload.Length;

        // FIN=1 + opcode=1 (text)
        if (payloadLen <= 125) {
            byte[] header = new byte[2];
            header[0] = 0b1000_0001;
            header[1] = (byte)payloadLen;
            await stream.WriteAsync(header, 0, header.Length);
        } else if (payloadLen <= ushort.MaxValue) {
            byte[] header = new byte[4];
            header[0] = 0b1000_0001;
            header[1] = 126;
            header[2] = (byte)((payloadLen >> 8) & 0xFF);
            header[3] = (byte)(payloadLen & 0xFF);
            await stream.WriteAsync(header, 0, header.Length);
        } else {
            byte[] header = new byte[10];
            header[0] = 0b1000_0001;
            header[1] = 127;
            ulong len = (ulong)payloadLen;
            header[2] = (byte)((len >> 56) & 0xFF);
            header[3] = (byte)((len >> 48) & 0xFF);
            header[4] = (byte)((len >> 40) & 0xFF);
            header[5] = (byte)((len >> 32) & 0xFF);
            header[6] = (byte)((len >> 24) & 0xFF);
            header[7] = (byte)((len >> 16) & 0xFF);
            header[8] = (byte)((len >> 8) & 0xFF);
            header[9] = (byte)(len & 0xFF);
            await stream.WriteAsync(header, 0, header.Length);
        }

        if (payloadLen > 0) {
            await stream.WriteAsync(payload, 0, payloadLen);
        }
    }

    public static async Task Main() {
        string ip = "127.0.0.1";
        int port = 80;
        var server = new TcpListener(IPAddress.Parse(ip), port);

        server.Start();
        Console.WriteLine("Server has started on {0}:{1}, Waiting for a connection…", ip, port);

        TcpClient client = server.AcceptTcpClient();
        Console.WriteLine("A client connected.");

        NetworkStream stream = client.GetStream();

        HttpClient httpClient = new HttpClient();
        bool handshaked = false;

        // enter to an infinite cycle to be able to handle every change in stream
        while (true) {
            while (!stream.DataAvailable);
            while (client.Available < 3); // match against "get"

            byte[] bytes = new byte[client.Available];
            stream.Read(bytes, 0, bytes.Length);
            string s = Encoding.UTF8.GetString(bytes);

            if (!handshaked && Regex.IsMatch(s, "^GET", RegexOptions.IgnoreCase)) {
                                Console.WriteLine("ayam");

                Console.WriteLine("=====Handshaking from client=====\n{0}", s);

                // 1. Obtain the value of the "Sec-WebSocket-Key" request header without any leading or trailing whitespace
                // 2. Concatenate it with "258EAFA5-E914-47DA-95CA-C5AB0DC85B11" (a special GUID specified by RFC 6455)
                // 3. Compute SHA-1 and Base64 hash of the new value
                // 4. Write the hash back as the value of "Sec-WebSocket-Accept" response header in an HTTP response
                string swk = Regex.Match(s, "Sec-WebSocket-Key: (.*)").Groups[1].Value.Trim();
                string swkAndSalt = swk + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
                byte[] swkAndSaltSha1 = System.Security.Cryptography.SHA1.Create().ComputeHash(Encoding.UTF8.GetBytes(swkAndSalt));
                string swkAndSaltSha1Base64 = Convert.ToBase64String(swkAndSaltSha1);

                // HTTP/1.1 defines the sequence CR LF as the end-of-line marker
                byte[] response = Encoding.UTF8.GetBytes(
                    "HTTP/1.1 101 Switching Protocols\r\n" +
                    "Connection: Upgrade\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Sec-WebSocket-Accept: " + swkAndSaltSha1Base64 + "\r\n\r\n");

                stream.Write(response, 0, response.Length);
                handshaked = true;
            } else {
                // Parse JSON from WebSocket message
                // assuming text is extracted as in code below
               
                Console.WriteLine("kambing");
                bool fin = (bytes[0] & 0b10000000) != 0,
                    mask = (bytes[1] & 0b10000000) != 0; // must be true, "All messages from the client to the server have this bit set"
                int opcode = bytes[0] & 0b00001111; // expecting 1 - text message
                ulong offset = 2,
                      msgLen = bytes[1] & (ulong)0b01111111;

                // Control frames
                if (opcode == 0x8) { // close
                    Console.WriteLine("Client sent close frame.");
                    client.Close();
                    break;
                }
                if (opcode == 0x9) { // ping
                    // Minimal pong support: reply with pong and same payload (if any).
                    // For simplicity, ignore payload parsing here and just send empty pong.
                    await stream.WriteAsync(new byte[] { 0b1000_1010, 0 }, 0, 2);
                    continue;
                }

                if (msgLen == 126) {
                    // bytes are reversed because websocket will print them in Big-Endian, whereas
                    // BitConverter will want them arranged in little-endian on windows
                    msgLen = BitConverter.ToUInt16(new byte[] { bytes[3], bytes[2] }, 0);
                    offset = 4;
                } else if (msgLen == 127) {
                    // To test the below code, we need to manually buffer larger messages — since the NIC's autobuffering
                    // may be too latency-friendly for this code to run (that is, we may have only some of the bytes in this
                    // websocket frame available through client.Available).
                    msgLen = BitConverter.ToUInt64(new byte[] { bytes[9], bytes[8], bytes[7], bytes[6], bytes[5], bytes[4], bytes[3], bytes[2] },0);
                    offset = 10;
                }

                if (msgLen == 0) {
                    Console.WriteLine("msgLen == 0");
                } else if (mask) {
                    byte[] decoded = new byte[msgLen];
                    byte[] masks = new byte[4] { bytes[offset], bytes[offset + 1], bytes[offset + 2], bytes[offset + 3] };
                    offset += 4;

                    for (ulong i = 0; i < msgLen; ++i)
                        decoded[i] = (byte)(bytes[offset + i] ^ masks[i % 4]);

                    JsonElement jsonObj = default;
                    bool hasJsonObj = false;
                    string text = Encoding.UTF8.GetString(decoded);
                    if(text[0] == '{')
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(text);
                            jsonObj = doc.RootElement.Clone(); // detach from doc lifetime
                            hasJsonObj = true;
                            Console.WriteLine("Parsed JSON: {0}", jsonObj.ToString());
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine("JSON parse error: {0}", ex.Message);
                        }
                    }

                    if (hasJsonObj
                        && jsonObj.ValueKind == JsonValueKind.Object
                        && jsonObj.TryGetProperty("type", out var typeEl)
                        && typeEl.ValueKind == JsonValueKind.String
                        && typeEl.GetString() == "request"
                        && jsonObj.TryGetProperty("path", out var pathEl)
                        && pathEl.ValueKind == JsonValueKind.String)
                    {
                        var path = pathEl.GetString() ?? "";
                        using var response = await httpClient.GetAsync("http://localhost:8080" + path);
                        response.EnsureSuccessStatusCode()
                            .WriteRequestToConsole();

                        var jsonResponse = await response.Content.ReadAsStringAsync();

                        Console.WriteLine($"response .... {jsonResponse}\n");

                        await SendWebSocketTextAsync(stream, jsonResponse);
                    }

                } else
                    Console.WriteLine("mask bit not set");

                Console.WriteLine();
            }
        }
    }
}