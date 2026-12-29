
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

sealed class TestCertificate : IAsyncDisposable
{
    public X509Certificate2 Certificate { get; }
    public string Pfx { get; }
    public string PfxPassword { get; }=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private readonly string directory=Directory.CreateTempSubdirectory("ac004d-certificate-").FullName;
    public TestCertificate()
    {
        using var key=RSA.Create(2048);
        var request=new CertificateRequest("CN=localhost",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new Oid("1.3.6.1.5.5.7.3.1")},false));
        Certificate=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2),DateTimeOffset.UtcNow.AddHours(3));
        Pfx=Path.Combine(directory,"localhost.pfx");
        File.WriteAllBytes(Pfx,Certificate.Export(X509ContentType.Pfx,PfxPassword));
    }
    public ValueTask DisposeAsync()
    {
        Certificate.Dispose();
        File.Delete(Pfx);
        Directory.Delete(directory);
        return ValueTask.CompletedTask;
    }
}
sealed class ApiHost(string root,TestCertificate certificate,int port,string environment,bool enabled,
    int limit=1000,string database="AutoCare360_AC004D_Integration",string keyVariant="shared-keys",bool serveAngular=false):IAsyncDisposable
{
    private Process? running;
    private readonly ConcurrentQueue<string> logs=new();
    private static string ApiDirectory => Path.GetFullPath("src/AutoCare360.Api");
    public string Logs=>string.Join('\n',logs);
    public int ProcessId => running?.Id ?? throw new CheckFailure("API process missing");
    public Browser Browser()=>new(port,certificate.Certificate.Thumbprint);
    public Browser? ReadinessBrowser { get; private set; }
    public async Task Start()
    {
        Launch();
        var deadline=DateTime.UtcNow.AddSeconds(25);
        var browser=ReadinessBrowser=Browser();
        while(DateTime.UtcNow<deadline)
        {
            if(running!.HasExited)throw new CheckFailure("API exited during startup: "+StartupCategory());
            try
            {
                using var result=await browser.Get("csrf",TimeSpan.FromSeconds(1));
                if((int)result.StatusCode is 204 or 404)return;
            }
            catch (HttpRequestException) {}
            catch (TaskCanceledException) {}
            await Task.Delay(75);
        }
        throw new CheckFailure("API did not become HTTPS ready");
    }
    public async Task ExpectStartupRejected()
    {
        Launch();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await running!.WaitForExitAsync(deadline.Token);
        if(running.ExitCode==0 || !Logs.Contains("dedicated local SQL Express catalog",StringComparison.Ordinal))
            throw new CheckFailure("expected unapproved database startup rejection");
    }
    public async Task<bool> ListensOnLoopbackOnly()
    {
        var processId=running?.Id ?? throw new CheckFailure("API process missing");
        using var inventory=Process.Start(new ProcessStartInfo("netstat.exe","-ano -p tcp")
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
        })!;
        var output=await inventory.StandardOutput.ReadToEndAsync();
        await inventory.WaitForExitAsync();
        var endpoints=output.Split('\n').Select(line=>line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
            .Where(p=>p.Length==5 && p[3]=="LISTENING" && p[4]==processId.ToString() &&
                p[1].EndsWith(":"+port,StringComparison.Ordinal)).Select(p=>p[1]).ToArray();
        return endpoints.Length>0 && endpoints.All(x=>x=="127.0.0.1:"+port || x=="[::1]:"+port);
    }
    private void Launch()
    {
        if(running is not null)throw new CheckFailure("API already launched");
        var key=Directory.CreateDirectory(Path.Combine(root,keyVariant)).FullName;
        var block=Path.Combine(root,"approved-synthetic-blocklist.txt");
        if(!File.Exists(block)) File.WriteAllText(block,Convert.ToHexString(RandomNumberGenerator.GetBytes(18)));
        var start=new ProcessStartInfo("dotnet")
        {
            WorkingDirectory=ApiDirectory,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        start.ArgumentList.Add(Path.Combine(ApiDirectory,"bin","Release","net10.0","AutoCare360.Api.dll"));
        foreach(var name in start.Environment.Keys.Where(k=>k.StartsWith("AuthenticationTesting",StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("ConnectionStrings",StringComparison.OrdinalIgnoreCase) || k.Contains("ForwardedHeaders",StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("Kestrel",StringComparison.OrdinalIgnoreCase) || k.StartsWith("EstimatePricing",StringComparison.OrdinalIgnoreCase)).ToArray())start.Environment.Remove(name);
        start.Environment["DOTNET_ENVIRONMENT"]=environment;
        start.Environment["ASPNETCORE_ENVIRONMENT"]=environment;
        start.Environment["ASPNETCORE_URLS"]=$"https://localhost:{port}";
        start.Environment["Kestrel__Certificates__Default__Path"]=certificate.Pfx;
        start.Environment["Kestrel__Certificates__Default__Password"]=certificate.PfxPassword;
        if(database.StartsWith("AutoCare360_AC004F_Followup_", StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC013B_Integration_", StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC012B_Integration_", StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC011C_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC010B_Integration_",StringComparison.Ordinal) || database=="AutoCare360_AC005B_Integration" || database.StartsWith("AutoCare360_AC006B_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC007B_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC008B_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC009B_Integration_",StringComparison.Ordinal)) start.Environment["AuthenticationTesting__ServiceRequestValidation"]="true";
        if(enabled) start.Environment["AuthenticationTesting__Enabled"]="true";
        start.Environment["AuthenticationTesting__EnableOperations"]="true";
        if(database == "AutoCare360_AC004D_Rerun_Integration")
            start.Environment["AuthenticationTesting__TenantIsolationRerun"]="true";
        if(serveAngular) start.Environment["AuthenticationTesting__ServeAngular"]="true";
        start.Environment["AuthenticationTesting__Port"]=port.ToString();
        start.Environment["AuthenticationTesting__KeyDirectory"]=key;
        start.Environment["AuthenticationTesting__PasswordBlocklist"]=block;
        start.Environment["AuthenticationTesting__RequestsPerSourcePerMinute"]=limit.ToString();
        start.Environment["AuthenticationTesting__RequestsGloballyPerMinute"]=limit.ToString();
        start.Environment["ConnectionStrings__AuthenticationTesting"]=$@"Server=.\SQLEXPRESS;Database={database};Integrated Security=true;TrustServerCertificate=true";

        if(database.StartsWith("AutoCare360_AC004F_Followup_", StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC013B_Integration_", StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC012B_Integration_", StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC011C_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC010B_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC007B_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC008B_Integration_",StringComparison.Ordinal) || database.StartsWith("AutoCare360_AC009B_Integration_",StringComparison.Ordinal))
        {
            var tenant = Environment.GetEnvironmentVariable("AC007B_TEST_TENANT");
            if(!Guid.TryParse(tenant,out _)) throw new CheckFailure("Synthetic tenant configuration missing");
            start.Environment["EstimatePricing__Tenants__"+tenant+"__Currency"]="USD";
            start.Environment["EstimatePricing__Tenants__"+tenant+"__MinorUnits"]="2";
            start.Environment["EstimatePricing__Tenants__"+tenant+"__TaxRate"]="0.08";
            start.Environment["EstimatePricing__Tenants__"+tenant+"__MaxDiscountRate"]="0.25";
            start.Environment["EstimatePricing__Tenants__"+tenant+"__Version"]="synthetic-v1";
        }
        running=Process.Start(start) ?? throw new CheckFailure("API launch failed");
        running.OutputDataReceived+=(_,e)=>{if(e.Data is not null)logs.Enqueue(e.Data);};
        running.ErrorDataReceived+=(_,e)=>{if(e.Data is not null)logs.Enqueue(e.Data);};
        running.BeginOutputReadLine();
        running.BeginErrorReadLine();
    }
    private string StartupCategory()
    {
        var text=Logs;
        if(text.Contains("certificate",StringComparison.OrdinalIgnoreCase))return "certificate configuration";
        if(text.Contains("address already in use",StringComparison.OrdinalIgnoreCase))return "port conflict";
        if(text.Contains("key directory",StringComparison.OrdinalIgnoreCase))return "key directory";
        if(text.Contains("SQL Express catalog",StringComparison.OrdinalIgnoreCase))return "database policy";
        return "unclassified";
    }
    public async Task Stop()
    {
        ReadinessBrowser?.Dispose();
        ReadinessBrowser=null;
        if(running is null)return;
        if(!running.HasExited)running.Kill();
        await running.WaitForExitAsync();
        running.Dispose();
        running=null;
    }
    public async ValueTask DisposeAsync()=>await Stop();
}
sealed class Browser:IDisposable
{
    private const string Route="/api/v1/auth/";
    private readonly HttpClient client;
    private readonly Dictionary<string,string> cookies=new(StringComparer.Ordinal);
    public string Xsrf=>cookies.GetValueOrDefault("XSRF-TOKEN","");
    public string Auth { get=>cookies.GetValueOrDefault("__Host-AutoCare360",""); set=>cookies["__Host-AutoCare360"]=value; }
    public Browser(int port,string thumbprint)
    {
        client=new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect=false,UseCookies=false,UseProxy=false,
            ServerCertificateCustomValidationCallback=(request, certificate, _, _)=>
                request.RequestUri?.Host=="localhost" && certificate?.Thumbprint==thumbprint
        }) {BaseAddress=new Uri($"https://localhost:{port}"),Timeout=Timeout.InfiniteTimeSpan};
    }
    public Task<HttpResponseMessage> Get(string suffix,TimeSpan? timeout=null)=>
        Send(new(HttpMethod.Get,Route+suffix),timeout);
    public Task<HttpResponseMessage> Raw(string path)=>Send(new(HttpMethod.Get,path));
    public Task<HttpResponseMessage> Post(string suffix,object? body=null,string? token=null) =>
        OperateAsync(HttpMethod.Post, Route + suffix, body, token);

    public Task<HttpResponseMessage> OperateAsync(HttpMethod method, string path, object? body=null, string? token=null)
    {
        var request=new HttpRequestMessage(method,path);
        if(body is not null)request.Content=JsonContent.Create(body);
        var value=token??Xsrf;
        if(value.Length>0)request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN",value);
        return Send(request);
    }
    public async Task<HttpResponseMessage> Send(HttpRequestMessage request,TimeSpan? timeout=null)
    {
        using (request)
        using (var deadline=new CancellationTokenSource(timeout??TimeSpan.FromSeconds(45)))
        {
            request.Headers.TryAddWithoutValidation("Cookie",string.Join("; ",cookies.Where(x=>x.Value.Length>0).Select(x=>x.Key+"="+x.Value)));
            var response=await client.SendAsync(request,deadline.Token);
            if(response.Headers.TryGetValues("Set-Cookie",out var values))
                foreach(var value in values)
                {
                    var cookie=value.Split(';',2)[0].Split('=',2);
                    cookies[cookie[0]]=cookie[1];
                }
            return response;
        }
    }
    public void Dispose()=>client.Dispose();
}
