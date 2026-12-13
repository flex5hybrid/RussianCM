using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

// Internal storage adapter. Only mount POST behind the trusted HTTPS gateway.
// Retrieval is strictly local to the administrator or a future authenticated Nexus adapter.
var builder = WebApplication.CreateBuilder(args);
var storage=Path.GetFullPath(builder.Configuration["EvidenceRoot"] ?? throw new Exception("Set EvidenceRoot"));
var port=builder.Configuration.GetValue("EvidencePort",18492);
const long max=2L<<30;
builder.WebHost.ConfigureKestrel(k=>
{
    k.Listen(IPAddress.Loopback,port);
    k.Limits.MaxRequestBodySize=max;
});
builder.Services.AddRateLimiter(o=>
{
    o.RejectionStatusCode=429;
    o.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(_ =>
        RateLimitPartition.GetFixedWindowLimiter("uploads",_=>new FixedWindowRateLimiterOptions
            {PermitLimit=8,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
});
var app=builder.Build();
Directory.CreateDirectory(storage);
var capacity=new SemaphoreSlim(2);
app.UseRateLimiter();
app.MapPost("/v1/evidence",async (HttpRequest request,HttpResponse response,CancellationToken cancel)=>
{
    if (request.ContentType!="video/x-matroska" || request.ContentLength is not (>=4 and <=max) ||
        request.Headers.ContainsKey("Origin") || request.Headers.ContainsKey("Content-Encoding")) return Results.BadRequest();
    string checksum=request.Headers["X-Content-SHA256"].ToString();
    if (checksum.Length!=64 || !checksum.All(Uri.IsHexDigit)) return Results.BadRequest();
    if (!capacity.Wait(0)) return Results.StatusCode(429);
    var id=Guid.NewGuid().ToString("N");
    var path=Path.Combine(storage,id);
    var temp=path+".partial";
    try
    {
        if (new DriveInfo(storage).AvailableFreeSpace < 3*max ||
            new DirectoryInfo(storage).EnumerateFiles().Sum(f=>f.Length) > (96L<<30))
            return Results.StatusCode(507);
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using(var dst=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
        {
            var block=new byte[65536];
            await request.Body.ReadExactlyAsync(block.AsMemory(0,4),cancel);
            if (!block.AsSpan(0,4).SequenceEqual(new byte[]{0x1a,0x45,0xdf,0xa3})) return Results.BadRequest();
            var n=4;
            while(n>0)
            {
                sha.AppendData(block,0,n);
                await dst.WriteAsync(block.AsMemory(0,n),cancel);
                n=await request.Body.ReadAsync(block,cancel);
            }
            if(dst.Length!=request.ContentLength ||
               !CryptographicOperations.FixedTimeEquals(sha.GetHashAndReset(),Convert.FromHexString(checksum)))
                return Results.UnprocessableEntity();
        }
        int.TryParse(request.Headers["X-Round"].ToString(),out var round);
        File.Move(temp,path+".mkv");
        try
        {
            await File.WriteAllTextAsync(path+".json",JsonSerializer.Serialize(new
                {id,round,checksum,bytes=request.ContentLength,received=DateTime.UtcNow}),cancel);
        }
        catch { File.Delete(path+".mkv"); throw; }
        response.Headers["X-Evidence-Id"]=id;
        return Results.StatusCode(201);
    }
    finally {capacity.Release();File.Delete(temp);}
});
if(builder.Configuration["SyntheticTest"]=="true")
{
    await app.StartAsync();
    try
    {
        using var client=new HttpClient { BaseAddress=new Uri($"http://127.0.0.1:{port}/") };
        byte[] data=[0x1a,0x45,0xdf,0xa3,0,1,2,3];
        var hash=Convert.ToHexString(SHA256.HashData(data));
        foreach (var valid in new[]{false,true})
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,"v1/evidence") {Content=new ByteArrayContent(data)};
            req.Content.Headers.ContentType=new("video/x-matroska");
            req.Headers.Add("X-Content-SHA256",valid?hash:new string('0',64));
            using var res=await client.SendAsync(req);
            if((int)res.StatusCode != (valid?201:422)) throw new Exception("Integrity check failed");
            if (!valid) continue;
            var id=res.Headers.GetValues("X-Evidence-Id").Single();
            if(!File.ReadAllBytes(Path.Combine(storage,id+".mkv")).SequenceEqual(data)) throw new Exception("Data mismatch");
        }
        Console.WriteLine("PASS 422 + 201 and receipt bytes");
    }
    finally {await app.StopAsync();}
}
else app.Run();
