namespace LethalOptimizer;
internal static class Policy
{
    public static bool SpamWarning(string origin,string message)=>
        (origin=="Coroner" && message=="Could not access dying player: Player is still alive!") ||
        (origin=="Unity Log" && message=="Sub-emitters may not use stop actions. The Stop action will not be executed.");

    public static bool AudioSlot(int id,int frame,bool stagger)
    {
        int phase=stagger ? id ^ (id >> 4) ^ (id >> 8) : id;
        return ((phase+frame)&(stagger?15:7))==0;
    }

    public static bool Water(string shader,string name)
    {
        if(shader=="Shader Graphs/WaterShaderHDRP") return true;
        if(shader!="HDRP/Lit" && shader!="HDRP/Water" && shader!="HDRP/Decal") return false;
        string n=name.ToLowerInvariant();
        if(n.Contains("blood") || n.Contains("tower") || n.Contains("pipe") || n.Contains("lens") ||
           n.Contains("bottle") || n.Contains("tank") || n.Contains("fall") || n.Contains("glass")) return false;
        return n=="water" || n.StartsWith("water_mat") || n.StartsWith("water (") || n.Contains("waterplane") ||
               n.Contains("floodwater") || n.Contains("puddle") || n.Contains("riverwater") || n.Contains("lakewater");
    }

    public static bool DeathClip(string type,string clip)
    {
        switch(type)
        {
            case "HoarderBugAI": case "KamikazieBugAI": return clip=="HoarderBugDie";
            case "SandSpiderAI": return clip=="SpiderDie";
            case "CrawlerAI": return clip=="CrawlerDie";
            case "ButlerEnemyAI": return clip=="ButlerPopDeath2";
            case "MaskedPlayerEnemy": return clip=="MaskedPlayerDie";
            default:return false;
        }
    }
    internal static bool ProtectedSurface(string name)
    {
        if(string.IsNullOrEmpty(name)) return true;
        const System.StringComparison ignore=System.StringComparison.OrdinalIgnoreCase;
        return name.IndexOf("door",ignore)>=0 || name.IndexOf("blocker",ignore)>=0 ||
               name.IndexOf("glass",ignore)>=0 || name.IndexOf("corner",ignore)>=0 ||
               name.IndexOf("trim",ignore)>=0 || name.IndexOf("wall",ignore)>=0 ||
               name.IndexOf("connector",ignore)>=0;
    }
    internal static bool PositiveScale(float x,float y,float z)=>x>0 && y>0 && z>0;
    internal static bool StockGlass(float r,float g,float b,float a)=>
        System.Math.Abs(r-.693f)<.002f && System.Math.Abs(g-.823f)<.002f &&
        System.Math.Abs(b-1)<.002f && System.Math.Abs(a-.29f)<.002f;
    internal static bool DefaultUv(float x,float y,float u,float v)=>x==1 && y==1 && u==0 && v==0;
    internal static bool OpaqueSlot(int queue,float surface,float refraction,bool transparent)=>
        queue<=2500 && surface==0 && refraction==0 && !transparent;
    internal static bool UltraOption(bool ultra,bool automatic,bool manual)=>manual || (ultra && automatic);
    internal static int MoonSector(float coordinate)=>(int)System.Math.Floor(coordinate/40d);
    internal static bool MicroShadow(float sizeSq)=>sizeSq>0 && sizeSq<1.2f*1.2f;
    internal static bool RemoteDetail(float sizeSq,float distanceSq)=>sizeSq>0 && sizeSq<4 && distanceSq>10000;
    // A fixed box cannot cross the range boundary before the eye travels this far.
    internal static float MoonMargin(float distanceSq)=>System.Math.Max(0f,System.Math.Abs((float)System.Math.Sqrt(distanceSq)-100f)-.01f);
    internal static bool GroundDetail(string name)=>name.StartsWith("grass") || name.StartsWith("groundgrass") ||
        name.StartsWith("microshrub") || name.StartsWith("smallshrub") || name.StartsWith("bush") ||
        name.StartsWith("pebble") || name.StartsWith("weed") || name.StartsWith("shrub");
    internal static bool MoonDetail(string name)=>GroundDetail(name) || name.StartsWith("litter") ||
        name.StartsWith("debris") || name.StartsWith("miscshelf") || name=="bolt" ||
        name=="meterboxdevice" || name=="cordconnector";
    internal static bool MoonStructure(string name)=>name.StartsWith("rock") || name.StartsWith("boulder") ||
        name.StartsWith("largepipe") || name.StartsWith("pipe") || name.StartsWith("catwalk") ||
        name.StartsWith("chainlink") || name.StartsWith("fence") || name.StartsWith("walkway") ||
        name.StartsWith("metalwalkway") || name.StartsWith("bridge") || name.StartsWith("cementraisedbridge") ||
        name.StartsWith("building") || name.StartsWith("scaffolding") || name.StartsWith("girder") ||
        name.StartsWith("silo") || name.StartsWith("brickwall");
    internal static bool SleepOrbitFeed(bool visible,bool sameTarget,bool protectedCamera)=>
        !visible && sameTarget && !protectedCamera;
    internal static bool ShipAway(bool inside,bool aboard,bool closed,float distanceSquared)=>
        inside || (!aboard && closed && distanceSquared>18*18);
    internal static bool MonitorDue(double now,ref double next)
    {
        const double step=1d/24;
        if(now<next) return false;
        next=now-next>=step ? now+step : next+step;
        return true;
    }
    internal static ulong GameplaySlice(ulong original)=>System.Math.Min(750000UL,original);
    internal static float GhostDelay(float delay)=>System.Math.Max(.5f,delay);
    internal static float RayMax(float x,float nearSq,float farSq)
    {
        float lengthSq=x*x+(x>=0 ? nearSq : farSq);
        return lengthSq<1e-8f ? 1f : x/(float)System.Math.Sqrt(lengthSq)+.0001f;
    }
    internal static bool IsolatedLight(float eye,float lamp,float radius)=>
        eye < -90 && lamp > -90 && lamp-eye>radius+60;
    internal static bool PortalRange(float distanceSq)=>distanceSq<=14*14;
    internal static float PortalClip(bool exterior,float requested)=>
        exterior ? System.Math.Max(200f,requested) : requested;
    internal static bool StillPose(float positionDeltaSq,float rotationDot)=>
        positionDeltaSq<=.0004f && rotationDot>=.9999905f;
    internal static bool PortalQuiet(double now,double lastMotion,float positionDeltaSq,float rotationDot)=>
        now-lastMotion>=.5 && StillPose(positionDeltaSq,rotationDot);
    internal static bool PortalDue(double now,ref double next,bool quiet=false)
    {
        double step=quiet ? 1d/15 : 1d/30;
        if(now<next) return false;
        // Keep the cadence on non-divisible frame rates. Never replay a backlog.
        next=(next<=0 || now-next>=step ? now : next)+step;
        return true;
    }
    internal static double NextMap(double now,double due)=>System.Math.Max(now+1d/12,due+1d/6);
    internal static bool OwnsBake(int started,int active,object expected,object actual)=>
        started==active && ReferenceEquals(expected,actual);
    internal static bool UiLayer(int layer)=>layer==5;
    internal static bool Departure(bool orbit,bool leaving)=>orbit || leaving;
    internal static long IndexTicks(long frequency)=>(long)System.Math.Round(frequency*(double)IndexMs/1000);
    internal const float DungeonMs=3.5f, IndexMs=1.2f;
    internal static bool ClientSkip(bool optIn,bool listening,bool server,bool client)=>
        optIn && listening && client && !server;
    internal static bool Fan(string name)=>name!=null &&
        (name.StartsWith("IndustrialFan",System.StringComparison.OrdinalIgnoreCase) ||
         name.StartsWith("CeilingFan",System.StringComparison.OrdinalIgnoreCase));
    internal static bool Pause(bool enabled,double now,double until)=>enabled && now<until;
    internal static bool GhostMessage(string text)=>text is
        "Flickering lights" or "Flickering flashlights" or "Facility ghost did OpenClose doors" or
        "Facility ghost messed with the lights" or "Facility ghost messed with breaker" or
        "Facility ghost attempts to open and close doors" or "Facility ghost attempts to lock and unlock doors" or
        "Facility ghost attempts to rage turrets" or "Facility ghost did nothing";
    internal static bool NoisyPrediction(string text)=>
        (text.Length==1 && text[0]>='D' && text[0]<='T') ||
        text.StartsWith("Setting prob to 0;",System.StringComparison.Ordinal) ||
        text.StartsWith("Enemy probability without number falloff:",System.StringComparison.Ordinal) ||
        text.StartsWith("Enemy number falloff probability:",System.StringComparison.Ordinal) ||
        (text.StartsWith("Enemy '",System.StringComparison.Ordinal) && text.Contains("' rarity:"));
    internal static int NavWorkers(int pool)=>System.Math.Max(1,System.Math.Min(3,pool-2));
    internal static int TileSlice(int count)=>System.Math.Max(1,(count+14)/15);
    internal static bool BufferPart(string name)=>name is "Pipe1" or "RustySteel" or "DarkSteel" or "SteelBar";
    internal static bool Sealed(int doors)=>doors>=2 && doors<int.MaxValue;
    internal static bool Patrol(int state,float distanceSq,int closed)=>
        state==0 && distanceSq>28*28 && Sealed(closed);
    internal static bool LockSocket(string name)=>name is "NormalDoor" or "NormalDoorLevel2" or "CaveDoorSmall";
    internal static bool KnownSocket(string name)=>LockSocket(name) ||
        name is "HallwayConnector" or "Level2WideHallwayOpeningDoor" or "Level2WideDoor" or "TunnelDoor" or "CaveDoorBig";

    internal static bool PortalHide(int hops,int closed,bool sightline)=>
        hops!=int.MaxValue && closed!=int.MaxValue && (closed>=2 || (hops>=3 && !sightline));
    internal static bool HudPipeline(string name,int mask,bool texture)=>
        name=="UICamera" && !texture && (mask==32 || mask==1056);
    internal static bool BackFacing(float signedMeters)=>signedMeters>1f;
    internal static bool EmptyAtlas(int width,int height,int count)=>width==16384 && height==8192 && count==0;
    internal static int GridChecks(int groups)=>(groups+7)/8;
    internal static int Chunk(float coord)=>(int)System.Math.Floor(coord/24f);
    internal static int Slice(int frame)=>(int)((uint)frame%6);
    internal static int QueueDepth(bool active,bool smooth,bool lowLatency) =>
        !active ? 0 : lowLatency ? 1 : smooth ? 2 : 0;
    internal static int Gain(string key,int level)=>key switch
    {
        "MaxActiveShadowLights" or "EnableStaticBatching" or "EnableFSR1" or "EnablePortalRoomCulling"=>2,
        "Language" or "MaxFPS" or "DisableVSync" or "SmoothFramePacing" or "ResolutionPreset"=>0,
        _=>level
    };
    internal static string Impact(string key,int level,bool ru=true)=>key switch
    {
        "ResolutionPreset"=>ru?"НАГРУЗКА: ВЫШЕ ПРИ РОСТЕ РАЗРЕШЕНИЯ":"GPU COST RISES WITH RESOLUTION",
        "MaxFPS" or "DisableVSync" or "SmoothFramePacing"=>ru?"ЛИМИТ И ПЛАВНОСТЬ FPS":"FPS LIMIT / FRAME PACING",
        "Language" or "ShowOverlayHotkey"=>ru?"0 FPS (ИНТЕРФЕЙС)":"0 FPS (INTERFACE)",
        _=>Gain(key,level) switch
        {
            2=>ru?"+FPS (ВЫСОКИЙ ПРИРОСТ)":"+FPS (HIGH GAIN)",
            1=>ru?"+FPS (СРЕДНИЙ ПРИРОСТ)":"+FPS (MEDIUM GAIN)",
            _=>ru?"0 FPS (ТОЛЬКО КАЧЕСТВО / АТМОСФЕРА)":"0 FPS (VISUAL / ATMOSPHERE ONLY)"
        }
    };
    internal static int SyncCount(bool disable,bool menu)=>disable || menu ? 0 : 1;
    internal static int MenuRate(int fps,bool menu)=>menu ? (fps<=0 ? 120 : System.Math.Min(fps,120)) : Rate(fps);
    internal static int NextCap(int fps)=>fps switch {0=>165,165=>144,144=>120,120=>60,_=>0};
    internal static int Rate(int fps)=>fps<=0 ? -1 : System.Math.Min(1000,fps);
    internal static bool Hitch(float ms)=>ms>14f;
    internal static int Advance(int index)=>(index+1)%300;
    internal static bool DistantPose(float sq,bool asleep)=>sq>(asleep?28*28:33*33);
    internal static float TrimHeight(bool lower)=>lower?3.2f:4.5f;
    internal static string Bound(double cpu,double gpu)=>cpu<=0 || gpu<=0 ? "[NO TIMING]" :
        cpu>gpu ? "[CPU BOUND]" : gpu>cpu ? "[GPU BOUND]" : "[MIXED]";
    // Maximum chord distance from central direction to tangent on a sphere.
    internal static float Span(float ratio) =>
        (float)System.Math.Sqrt(2-2*System.Math.Sqrt(System.Math.Max(0,1-ratio*ratio)))+.0001f;
    // The global TMP setter must pass through every other graphic, including identical text.
    internal static bool VanillaStatus(object field,object clock,object weight) =>
        field!=null && (ReferenceEquals(field,clock) || ReferenceEquals(field,weight));
    internal static bool SmallProp(float sq)=>sq>0 && sq<3.24f;
    internal static bool Settled(bool loop,float time)=>!loop && time>=1;
    internal static long Ticks(float ms,long frequency) => (long)(frequency*(double)System.Math.Clamp(ms,.1f,1f)/1000d);
    internal static bool Distant(float squared,int meters) => squared>meters*meters;
    internal static int End(int start,int count,int budget) => System.Math.Min(count,start+budget);
    internal static bool Hide(float squared,int range,bool hidden)
    {
        int limit=System.Math.Min(35,System.Math.Max(30,range));
        if(hidden) limit-=5;
        return squared>limit*limit;
    }
    internal static float Interval(int hz) => 1f / System.Math.Max(10,System.Math.Min(15,hz));
    internal const int MinDistance = 35, MaxDistance = 45, MinDecal = 1, MaxDecal = 100;
    internal static bool Cull(float squared, int range, bool alreadyOff)
    {
        int limit = System.Math.Max(MinDistance, System.Math.Min(range, MaxDistance));
        if (alreadyOff) limit -= 5;
        return squared > limit * limit;
    }
    internal static int Decal(int value) => System.Math.Max(MinDecal, System.Math.Min(MaxDecal, value));
}
