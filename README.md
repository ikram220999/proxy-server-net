# localwebsocketserver

## Reverse proxy “tunneling” (test.app → localhost:8080)

This repo includes a minimal reverse proxy in `proxy.cs`:

- Incoming: `http://test.app:8081/...`
- Forwards to: `http://localhost:8080/...`
- Returns the upstream HTML/assets back to the browser (basic reverse proxy)

### 1) Map `test.app` to localhost (Windows)

Edit your hosts file (run editor as Administrator):

`C:\Windows\System32\drivers\etc\hosts`

Add:

```
127.0.0.1 test.app
```

### 2) Run your upstream app on `http://localhost:8080`

Whatever server you want to “tunnel” (Vite, ASP.NET, etc) should be listening on `8080`.

### 3) Run the proxy

This proxy listens on port `8081` by default.

- If you have the .NET SDK:

```powershell
dotnet new console -n ProxyTmp
cd ProxyTmp
copy ..\proxy.cs .\Program.cs
dotnet run
```

Then open:

- `http://test.app:8081/`

### Optional: use port 80

Port 80 usually requires admin privileges + a URLACL reservation. Start with `8081` first.

