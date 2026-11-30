using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OrbusRebornManager;

public sealed record RemoteServerProfile(string Host, string User, string KeyPath, string Folder);
public sealed record RemoteModSnapshot(string Manifest, string? Settings, string ComponentHash, string? SettingsHash);

public sealed class RemoteServerService
{
    private readonly RemoteServerProfile profile;
    public RemoteServerService(RemoteServerProfile profile)
    {
        if (!Regex.IsMatch(profile.Host, @"\A[A-Za-z0-9][A-Za-z0-9.-]{0,252}\z") ||
            !Regex.IsMatch(profile.User, @"\A[a-z_][a-z0-9_-]{0,31}\z") ||
            string.IsNullOrWhiteSpace(profile.Folder) || profile.Folder.Length > 512 ||
            !File.Exists(profile.KeyPath))
            throw new InvalidOperationException("Enter a host, SSH username, existing private key and remote server folder.");
        this.profile = profile;
    }

    private const string Script = """
import sys, json, base64, pathlib, hashlib, subprocess, os, tempfile, fcntl, re
q=json.loads(base64.b64decode(sys.stdin.read()))
root=pathlib.Path(q['folder']).expanduser()
if not root.is_absolute() or not (root/'docker-compose.yml').is_file() or not (root/'content').is_dir():
    raise ValueError('Remote folder is not an Orbus server checkout')
active=root/'mods'/'components'
disabled=root/'.orbusmanager'/'disabled-components'
def check(p):
    if p.is_symlink() or p.parent.is_symlink() or p.parent.parent.is_symlink():
        raise ValueError('Linked component paths are not supported')
    return p
def read(p,limit):
    check(p)
    if not p.exists(): return None
    if not p.is_file() or p.stat().st_size>limit: raise ValueError('Invalid file or size')
    return p.read_bytes()
def digest(b): return None if b is None else hashlib.sha256(b).hexdigest()
def name(s,pat):
    if not isinstance(s,str) or not re.fullmatch(pat,s): raise ValueError('Invalid filename')
    return s
def manifest(b):
    return next((l for l in b.decode('utf-8-sig').splitlines()[:32] if l.startswith('// @orbus-server-mod ')), '')
def compose(*args):
    result=subprocess.run(['sudo','-n','docker','compose','-f',str(root/'docker-compose.yml'),*args],cwd=root,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,timeout=150)
    if result.returncode: raise RuntimeError((result.stderr or result.stdout)[-2000:])
    return result.stdout
def atomic(p,data):
    fd,tmp=tempfile.mkstemp(dir=p.parent,prefix='.rm-')
    try:
        with os.fdopen(fd,'wb') as f: f.write(data); f.flush(); os.fsync(f.fileno())
        os.chmod(tmp,(p.stat().st_mode & 0o777) if p.exists() else 0o644)
        os.replace(tmp,p)
    finally:
        if os.path.exists(tmp): os.unlink(tmp)
action=q['action']
if action=='status': out=compose('ps','-a','--format','json')
elif action=='start': out=compose('up','-d')
elif action=='stop': out=compose('stop')
elif action=='restart': out=compose('restart','game','api')
elif action=='reload': out=compose('restart','game')
elif action=='logs': out=compose('logs','--no-color','--timestamps','--tail','180','game','api')
elif action=='query':
    args=q['args']
    if not isinstance(args,list) or len(args)<6 or args[:4]!=['exec','-T','api','node'] or args[4]!='-e' or not all(isinstance(a,str) for a in args):
        raise ValueError('Invalid character query')
    out=compose(*args)
elif action=='gift':
    import urllib.parse
    char=q['args'][0]
    item=int(q['args'][1])
    if not isinstance(char,str) or not 0<len(char)<=80 or any(ord(c)<32 or c in '/\\' for c in char) or item<=1:
        raise ValueError('Invalid character or item')
    out=compose('exec','-T','api','curl','-fsS','--max-time','12','http://localhost:3000/admin/updateinventory/'+urllib.parse.quote(char,safe='')+'/'+str(item))
elif action=='serverinfo':
    out=compose('exec','-T','api','curl','-fsS','--max-time','9','http://localhost:3000/serverinfo')
elif action=='catalog':
    b=read(root/'content'/'items'/'item-serverdata.txt',16777216)
    if b is None: raise ValueError('Item catalogue not found')
    out=b.decode('utf-8-sig')
elif action=='import':
    n=name(q['component'],r'[A-Za-z0-9_.-]{1,100}\.js')
    p=check(active/n)
    other=check(disabled/n)
    if p.exists() or other.exists(): raise ValueError('Component already installed; no overwrite')
    data=base64.b64decode(q['data'],validate=True)
    if not 0<len(data)<=2097152: raise ValueError('Invalid component size')
    active.mkdir(parents=True,exist_ok=True)
    fd,tmp=tempfile.mkstemp(dir=active,prefix='.rm-import-')
    try:
        with os.fdopen(fd,'wb') as f: f.write(data); f.flush(); os.fsync(f.fileno())
        os.chmod(tmp,0o644)
        os.link(tmp,p)
    finally:
        os.unlink(tmp)
    out='Component imported. Restart game to load it.'
elif action in ('worldread','worldsave'):
    config=check(root/'config'/'orbus.config.json')
    old=read(config,262144)
    if old is None: raise ValueError('Missing server configuration')
    obj=json.loads(old)
    if not isinstance(obj,dict): raise ValueError('Invalid config')
    if action=='worldread':
        out={'ServerName':obj.get('serverName','OrbusVR Community Server'),'Motd':obj.get('motd',''),'AllowNewAccounts':obj.get('allowNewAccounts',True),'MaxCharacters':obj.get('maxCharacters',2),'VeryRareDropChance':obj.get('veryRareDropChance',10),'FileSha256':digest(old)}
    else:
        if digest(old)!=q['settingsHash']: raise ValueError('Configuration changed; refresh first')
        edit=json.loads(base64.b64decode(q['data']))
        n,m,a,c,v=[edit[k] for k in ('ServerName','Motd','AllowNewAccounts','MaxCharacters','VeryRareDropChance')]
        if not isinstance(n,str) or not 0<len(n.strip())<=90 or any(ord(x)<32 for x in n) or not isinstance(m,str) or len(m)>400 or any(ord(x)<32 and x!='\n' for x in m) or type(a)!=bool or type(c)!=int or not 1<=c<=20 or type(v) not in (int,float) or not 0<=v<=100: raise ValueError('Invalid world settings')
        obj.update(serverName=n.strip(),motd=m,allowNewAccounts=a,maxCharacters=c,veryRareDropChance=v)
        backup=check(root/'.orbusmanager'/'backups'/'world-settings')
        backup.mkdir(parents=True,exist_ok=True)
        fd,filename=tempfile.mkstemp(dir=backup,prefix='world-',suffix='.json')
        with os.fdopen(fd,'wb') as f: f.write(old)
        if read(config,262144)!=old: raise ValueError('Config changed during save')
        atomic(config,(json.dumps(obj,indent=2)+'\n').encode())
        out=filename
elif action=='deploy':
    paths={'Runemage.js':active/'Runemage.js','Practicedummy.js':active/'Practicedummy.js','15-RebornWorldTrainer.json':root/'content'/'dialog'/'15-RebornWorldTrainer.json'}
    bundle=q['bundle']
    if not isinstance(bundle,dict) or not bundle or not set(bundle).issubset(paths): raise ValueError('Unknown deployment target')
    plan=[]
    for n,encoded in bundle.items():
        p=check(paths[n])
        data=base64.b64decode(encoded,validate=True)
        if not 0<len(data)<=2097152: raise ValueError('Invalid deployment file size')
        if n.endswith('.js'):
            if read(disabled/n,2097152) is not None: raise ValueError('Enable disabled component before updating: '+n)
            expected='OrbusAbilities' if n=='Runemage.js' else 'RebornWorld'
            if json.loads(manifest(data)[len('// @orbus-server-mod '):])['id']!=expected: raise ValueError('Wrong mod manifest: '+n)
        else: json.loads(data)
        old=read(p,2097152)
        if old==data: continue
        if old is not None and n.endswith('.js'):
            line=manifest(old)
            if not line or json.loads(line[len('// @orbus-server-mod '):])['id']!=expected: raise ValueError('Unknown existing override: '+n)
        if old is not None and n.endswith('.json'): raise ValueError('Different trainer dialogue exists; reconcile manually')
        plan.append((p,data,old))
    backup=check(root/'.orbusmanager'/'backups'/'deployments')
    backup.mkdir(parents=True,exist_ok=True)
    journal=pathlib.Path(tempfile.mkdtemp(dir=backup,prefix='deploy-'))
    for p,data,old in plan:
        if old is not None: (journal/p.name).write_bytes(old)
    done=[]
    try:
        for p,data,old in plan:
            if read(p,2097152)!=old: raise ValueError('File changed during deployment: '+p.name)
            p.parent.mkdir(parents=True,exist_ok=True)
            atomic(p,data)
            done.append((p,data,old))
    except Exception:
        for p,data,old in reversed(done):
            if read(p,2097152)==data:
                if old is None: p.unlink()
                else: atomic(p,old)
        raise
    out='Updated '+str(len(plan))+' files. Settings preserved. Backup: '+str(journal)+'. Reload game mods to apply.'
elif action=='list':
    out=[]
    for folder,enabled in [(active,True),(disabled,False)]:
        check(folder)
        if not folder.exists(): continue
        for p in sorted(folder.glob('*.js')):
            if not re.fullmatch(r'[A-Za-z0-9_.-]{1,100}\.js',p.name): continue
            b=read(p,2097152)
            out.append({'FileName':p.name,'Enabled':enabled,'HasSettings':enabled and bool(manifest(b))})
elif action in ('read','save','toggle'):
    n=name(q['component'],r'[A-Za-z0-9_.-]{1,100}\.js')
    p=check(active/n)
    if action=='toggle':
        src,dst=(p,check(disabled/n)) if q['enabled'] else (check(disabled/n),p)
        if read(src,2097152) is None or dst.exists(): raise ValueError('Component state changed; refresh')
        dst.parent.mkdir(parents=True,exist_ok=True)
        # link fails rather than overwriting an unexpected destination
        os.link(src,dst); src.unlink()
        out='Component moved. Restart required.'
    else:
        b=read(p,2097152)
        if b is None: raise ValueError('Component is no longer enabled')
        line=manifest(b)
        if not line or len(line)>65536: raise ValueError('Invalid manifest')
        m=json.loads(line[len('// @orbus-server-mod '):])
        sf=name(m['settingsFile'],r'[A-Za-z][A-Za-z0-9_.-]{0,79}\.settings\.json')
        if sf!=m['id']+'.settings.json': raise ValueError('Invalid settings path')
        dest=check(active/sf)
        old=read(dest,65536)
        if action=='read':
            out={'Manifest':line,'Settings':None if old is None else old.decode('utf-8-sig'),'ComponentHash':digest(b),'SettingsHash':digest(old)}
        else:
            lock=check(active/'.rm-settings.lock')
            with os.fdopen(os.open(lock,os.O_CREAT|os.O_NOFOLLOW|os.O_WRONLY,0o600),'w') as f:
                fcntl.flock(f,fcntl.LOCK_EX)
                b=read(p,2097152); old=read(dest,65536)
                if digest(b)!=q['componentHash'] or digest(old)!=q['settingsHash']: raise ValueError('Remote settings or mod changed; reopen settings')
                data=base64.b64decode(q['data'],validate=True)
                if len(data)>65536 or not isinstance(json.loads(data),dict): raise ValueError('Invalid settings data')
                if old is not None:
                    backup=root/'.orbusmanager'/'backups'/'remote-settings'
                    check(backup)
                    backup.mkdir(parents=True,exist_ok=True)
                    fd,tmp=tempfile.mkstemp(dir=backup,prefix=sf+'-')
                    with os.fdopen(fd,'wb') as f2: f2.write(old)
                atomic(dest,data)
                out='Settings saved'
else: raise ValueError('Unknown action')
print(json.dumps(out,ensure_ascii=True))
""";

    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
    private async Task<T> RunAsync<T>(string action, string? component = null,
        bool enabled = false, RemoteModSnapshot? snapshot = null, string? settings = null,
        string[]? args = null, byte[]? bytes = null, System.Collections.Generic.Dictionary<string,string>? bundle = null)
    {
        string payload = B64(JsonSerializer.Serialize(new {
            folder = profile.Folder, action, component, enabled,
            componentHash = snapshot?.ComponentHash, settingsHash = snapshot?.SettingsHash,
            args, bundle, data = bytes != null ? Convert.ToBase64String(bytes) : settings == null ? null : B64(settings)
        }));
        // All shell parameters are fixed text or base64, not user-controlled shell syntax.
        // Use the Windows OpenSSH known_hosts file, never bypass host verification.
        string remote = "python3 -c 'import base64;exec(base64.b64decode(\"" +
            B64(Script) + "\"))'";
        using var process = new Process { StartInfo = new ProcessStartInfo {
            FileName = "ssh.exe", UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        }};
        foreach (string arg in new[] { "-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
            "-o", "IdentitiesOnly=yes", "-o", "ConnectTimeout=8", "-i", profile.KeyPath,
            profile.User+"@"+profile.Host, remote })
            process.StartInfo.ArgumentList.Add(arg);
        if (!process.Start()) throw new InvalidOperationException("Could not start Windows OpenSSH.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(175));
        try
        {
            await process.StandardInput.WriteAsync(payload.AsMemory(), cts.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree:true); } catch { }
            throw new TimeoutException("SSH timed out. Refresh to confirm the actual remote state.");
        }
        string output = await stdout, error = await stderr;
        if (process.ExitCode != 0)
            throw new InvalidOperationException("SSH operation failed: " +
                error.Trim()[..Math.Min(error.Trim().Length,2000)] +
                "\nVerify SSH in PowerShell first (including the host key).");
        return JsonSerializer.Deserialize<T>(output) ??
            throw new InvalidOperationException("Invalid remote response.");
    }

    public async Task<ServerHostStatus> GetStatusAsync() => ServerHostService.ParseStatusOutput(await RunAsync<string>("status"));
    public Task<string> QueryCharacterAsync(params string[] args) => RunAsync<string>("query", args: args);
    public Task<string> ServerInfoAsync() => RunAsync<string>("serverinfo");
    public Task<string> GiveBaseItemAsync(string character, int itemId) =>
        RunAsync<string>("gift",args:new[] { character, itemId.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    public Task<string> CatalogAsync() => RunAsync<string>("catalog");
    public async Task<string> ImportAsync(string path)
    {
        if (new FileInfo(path).Length is <= 0 or > 2097152)
            throw new InvalidOperationException("Component file must be between 1 byte and 2 MB.");
        return await RunAsync<string>("import",Path.GetFileName(path),bytes:await File.ReadAllBytesAsync(path));
    }
    public Task<ServerWorldSnapshot> ReadWorldAsync() => RunAsync<ServerWorldSnapshot>("worldread");
    public Task<string> SaveWorldAsync(ServerWorldEdit edit, string expectedHash) =>
        RunAsync<string>("worldsave",snapshot:new RemoteModSnapshot("",null,"",expectedHash),settings:JsonSerializer.Serialize(edit));
    public async Task<string> DeployAbilitiesAsync(string checkout)
    {
        var files = new System.Collections.Generic.Dictionary<string,string> {
            ["Runemage.js"] = Path.Combine(checkout,"server","abilities","Runemage.js"),
            ["Practicedummy.js"] = Path.Combine(checkout,"server","research","Practicedummy-world-trainer.js"),
            ["15-RebornWorldTrainer.json"] = Path.Combine(checkout,"server","research","15-RebornWorldTrainer.json")
        };
        var bundle = new System.Collections.Generic.Dictionary<string,string>();
        foreach (var entry in files)
        {
            if (new FileInfo(entry.Value).Length is <= 0 or > 2097152) throw new InvalidOperationException("Invalid deployment source: "+entry.Key);
            bundle[entry.Key] = Convert.ToBase64String(await File.ReadAllBytesAsync(entry.Value));
        }
        return await RunAsync<string>("deploy",bundle:bundle);
    }
    public Task<string> ReloadAsync() => RunAsync<string>("reload");
    public Task<string> StartAsync() => RunAsync<string>("start");
    public Task<string> StopAsync() => RunAsync<string>("stop");
    public Task<string> RestartAsync() => RunAsync<string>("restart");
    public async Task<long> ExportLogsAsync(string destination)
    {
        string full = Path.GetFullPath(destination);
        string temp = Path.Combine(Path.GetDirectoryName(full)!, ".rm-log-" + Guid.NewGuid().ToString("N") + ".tmp");
        // Fixed remote program, encoded folder only; stream all retained logs to disk.
        string script = """
import sys, pathlib, base64, subprocess
root=pathlib.Path(base64.b64decode(sys.argv[1]).decode()).expanduser()
if not root.is_absolute() or not (root/'docker-compose.yml').is_file(): raise ValueError('Invalid checkout')
sys.exit(subprocess.call(['sudo','-n','docker','compose','-f',str(root/'docker-compose.yml'),'logs','--no-color','--timestamps','game','api'],cwd=root,stderr=sys.stdout))
""";
        string command = "python3 -c 'import base64;exec(base64.b64decode(\"" + B64(script) + "\"))' '" + B64(profile.Folder) + "'";
        using var proc = new Process { StartInfo = new ProcessStartInfo {
            FileName = "ssh.exe", UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        }};
        foreach (string arg in new[] {"-T","-o","BatchMode=yes","-o","StrictHostKeyChecking=yes","-o","IdentitiesOnly=yes","-o","ConnectTimeout=8","-i",profile.KeyPath,profile.User+"@"+profile.Host,command})
            proc.StartInfo.ArgumentList.Add(arg);
        bool started = false;
        try
        {
            if (!proc.Start()) throw new InvalidOperationException("Could not start SSH.");
            started = true;
            proc.StandardInput.Close();
            var error = proc.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            await using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
            {
                await proc.StandardOutput.BaseStream.CopyToAsync(output,timeout.Token);
                await proc.WaitForExitAsync(timeout.Token);
            }
            string stderr = await error;
            if (proc.ExitCode != 0) throw new InvalidOperationException("Remote log export failed: " + stderr);
            long bytes = new FileInfo(temp).Length;
            File.Move(temp,full,true);
            return bytes;
        }
        finally
        {
            if (started && !proc.HasExited) try { proc.Kill(entireProcessTree:true); } catch { }
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
    public Task<string> LogsAsync() => RunAsync<string>("logs");
    public Task<ServerComponentRow[]> ListAsync() => RunAsync<ServerComponentRow[]>("list");
    public Task<RemoteModSnapshot> ReadAsync(string file) => RunAsync<RemoteModSnapshot>("read",file);
    public Task<string> ToggleAsync(ServerComponentRow row) => RunAsync<string>("toggle",row.FileName,row.Enabled);
    public Task<string> SaveAsync(string file, RemoteModSnapshot snapshot, string settings) =>
        RunAsync<string>("save",file,snapshot:snapshot,settings:settings);
}
