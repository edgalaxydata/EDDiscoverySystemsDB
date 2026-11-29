using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.GZip;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace EDDiscoverySystemsDB;

public class SystemsDB(IOptions<SystemsDBSettings> options, ILogger<SystemsDB> logger, IHttpClientFactory httpClientFactory)
{
    private readonly SystemsDBSettings _settings = options.Value;

    private readonly ILogger _logger = logger;

    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;

    private static readonly HashSet<string> _surveys = new(StringComparer.OrdinalIgnoreCase)
    {
        "2MASS",
        "HD",
        "LTT",
        "TYC",
        "NGC",
        "HR",
        "LFT",
        "LHS",
        "LP",
        "Wolf",
        "IHA2007",
        "USNO-A2.0",
        "2547",
        "DBP2006",
        "NOMAD1",
        "OJV2009",
        "PSR",
        "SSTGLMC",
        "StKM",
        "UGCS"
    };

    private static readonly int[] _gridZ =
    [
         0,
         2,
         4,
         5,
         6,
         7,
         8,
         9,
        10,
        11,
        12,
        13,
        15,
        17,
        19,
        24,
        29,
        34,
        39,
        44,
        49,
        54,
        59,
        64,
        69
    ];

    private static readonly int[] _gridX =
    [
         0,
         4,
         9,
        11,
        13,
        15,
        16,
        17,
        18,
        19,
        20,
        21,
        22,
        23,
        25,
        27,
        29,
        34,
        39
    ];

    private static readonly Dictionary<string, EDStar> _spanshToEDStar = new(StringComparer.OrdinalIgnoreCase)
    {
        { "O (Blue-White) Star", EDStar.O },
        { "B (Blue-White) Star", EDStar.B },
        { "A (Blue-White) Star", EDStar.A },
        { "F (White) Star", EDStar.F },
        { "G (White-Yellow) Star", EDStar.G },
        { "K (Yellow-Orange) Star", EDStar.K },
        { "M (Red dwarf) Star", EDStar.M },
        { "L (Brown dwarf) Star", EDStar.L },
        { "T (Brown dwarf) Star", EDStar.T },
        { "Y (Brown dwarf) Star", EDStar.Y },
        { "Herbig Ae Be Star", EDStar.AeBe },
        { "Herbig Ae/Be Star", EDStar.AeBe },
        { "T Tauri Star", EDStar.TTS },
        { "Wolf-Rayet Star", EDStar.W },
        { "Wolf-Rayet N Star", EDStar.WN },
        { "Wolf-Rayet NC Star", EDStar.WNC },
        { "Wolf-Rayet C Star", EDStar.WC },
        { "Wolf-Rayet O Star", EDStar.WO },
        { "C Star", EDStar.C },
        { "CN Star", EDStar.CN },
        { "CJ Star", EDStar.CJ },
        { "MS-type Star", EDStar.MS },
        { "S-type Star", EDStar.S },
        { "White Dwarf (D) Star", EDStar.D },
        { "White Dwarf (DA) Star", EDStar.DA },
        { "White Dwarf (DAB) Star", EDStar.DAB },
        { "White Dwarf (DAZ) Star", EDStar.DAZ },
        { "White Dwarf (DAV) Star", EDStar.DAV },
        { "White Dwarf (DB) Star", EDStar.DB },
        { "White Dwarf (DBZ) Star", EDStar.DBZ },
        { "White Dwarf (DBV) Star", EDStar.DBV },
        { "White Dwarf (DQ) Star", EDStar.DQ },
        { "White Dwarf (DC) Star", EDStar.DC },
        { "White Dwarf (DCV) Star", EDStar.DCV },
        { "Neutron Star", EDStar.N },
        { "Black Hole", EDStar.H },
        { "A (Blue-White super giant) Star", EDStar.A_BlueWhiteSuperGiant },
        { "F (White super giant) Star", EDStar.F_WhiteSuperGiant },
        { "M (Red super giant) Star", EDStar.M_RedSuperGiant },
        { "M (Red giant) Star", EDStar.M_RedGiant},
        { "K (Yellow-Orange giant) Star", EDStar.K_OrangeGiant },
        { "Supermassive Black Hole", EDStar.SuperMassiveBlackHole },
        { "B (Blue-White super giant) Star", EDStar.B_BlueWhiteSuperGiant },
        { "G (White-Yellow super giant) Star", EDStar.G_WhiteSuperGiant },
    };

    private readonly Dictionary<(string, int), Sector> _sectors = [];
    
    private readonly Dictionary<int, Sector> _sectorList = [];

    private readonly Dictionary<string, int> _sectorNames = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<long, string> _names = [];

    private readonly Dictionary<long, string> _origNames = [];

    private readonly Dictionary<long, SystemEntry> _systems = [];

    private readonly HashSet<long> _permitSystems = [];

    private readonly HashSet<long> _excludeSystems =
    [
        349203072180, // SingleLightTest
        353498039476, // BinaryLightTest
        357793006772, // BinaryLightTest B
        4099286239595, // AssetViewerSystem
        7780433924818, // Test
        9154823459538, // Test2
        9704579273426, // TestRender
        7780433957586, // Training
        8055311864530 // Destination
    ];

    private static readonly Dictionary<string, string> _selectors = new()
    {
        ["All"] = "All",
        ["Bubble"] = "810",
        ["ExtendedBubble"] = "608,609,610,611,612,708,709,710,711,712,808,809,810,811,812,908,909,910,911,912,1008,1009,1010,1011,1012",
        ["BubbleColonia"] = "608,609,610,611,612,708,709,710,711,712,808,809,810,811,812,908,909,910,911,912,1008,1009,1010,1011,1012,1108,1109,1110,1207,1208,1209,1306,1307,1308,1405,1406,1407,1504,1505,1603,1604,1703"
    };

    private static int GetEstimatedSystemsCount(SystemsDBSettings settings, string sysDumpPath)
    {
        int baseCount = settings.EstimatedSystemCount;
        int comprCount = baseCount;
        var now = DateTimeOffset.UtcNow;

        if (File.Exists(sysDumpPath) && settings.EstimatedSystemRowCompressedSize is { } estRowComprSize)
        {
            long dumpsize = new FileInfo(sysDumpPath).Length;
            comprCount = (int)(dumpsize / estRowComprSize);
        }

        if (settings is { EstimatedSystemCountEpoch: { } epoch, EstimatedSystemsPerDay: { } perDay })
        {
            baseCount += (int)((now - epoch).TotalDays * perDay);
        }

        return Math.Max(baseCount, comprCount);
    }

    private SqliteConnection CreateConnection(string selname)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_settings.BasePath, $"EDDSystem-{selname}.sqlite")
        };

        return new SqliteConnection(csb.ToString());
    }
    
    public void Init(int estSysCount)
    {
        _systems.EnsureCapacity(estSysCount);

        foreach (string selname in _selectors.Keys)
        {
            Init(selname);
        }

        LoadExisting();
    }

    private void Init(string selname)
    {
        using var conn = CreateConnection(selname);
        conn.Open();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS Register (" +
                    "ID TEXT PRIMARY KEY NOT NULL, " +
                    "ValueInt INTEGER, " +
                    "ValueDouble DOUBLE, " +
                    "ValueString TEXT, " +
                    "ValueBlob BLOB" +
                ")";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS Sectors (" +
                    "id INTEGER PRIMARY KEY NOT NULL, " +
                    "gridid INTEGER, " +
                    "Name TEXT NOT NULL COLLATE NOCASE" +
                ")";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS SystemTable (" +
                    "edsmid INTEGER PRIMARY KEY NOT NULL , " +
                    "sectorid INTEGER, " +
                    "nameid INTEGER, " +
                    "x INTEGER, " +
                    "y INTEGER, " +
                    "z INTEGER, " +
                    "info INTEGER" +
                ")";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS Names (" +
                    "id INTEGER PRIMARY KEY NOT NULL , " +
                    "Name TEXT NOT NULL COLLATE NOCASE " +
                ")";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS Aliases (" +
                    "edsmid INTEGER PRIMARY KEY NOT NULL, " +
                    "edsmid_mergedto INTEGER, " +
                    "name TEXT COLLATE NOCASE" +
                ")";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS PermitSystems (" +
                    "edsmid INTEGER PRIMARY KEY NOT NULL" +
                ")";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT OR IGNORE INTO Register (ID, ValueInt) VALUES ('DBVer', 213)";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT OR IGNORE INTO Register (ID, ValueString) VALUES ('DBSource', 'SPANSH')";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT OR IGNORE INTO Register (ID, ValueString) VALUES ('EDSMGridIDs', @GridIds)";
            cmd.Parameters.AddWithValue("@GridIds", _selectors.TryGetValue(selname, out string? gridids) ? gridids : "All");
            cmd.ExecuteNonQuery();
        }
    }

    private void LoadExisting()
    {
        using var conn = CreateConnection("All");
        conn.Open();

        _logger.LogInformation("Loading sectors");
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, Name, GridId FROM Sectors";
            using var rdr = cmd.ExecuteReader();

            while (rdr.Read())
            {
                var sector = new Sector(
                    rdr.GetInt32(0),
                    rdr.GetString(1),
                    rdr.GetInt32(2)
                );

                _sectors[(sector.Name.ToLowerInvariant(), sector.GridId)] = sector;
                _sectorList[sector.Id] = sector;

                if (sector.Id < 0)
                {
                    int nameid = -sector.Id / 10000;
                    string name = sector.Name;

                    if (!_sectorNames.ContainsKey(name))
                    {
                        _sectorNames[name] = nameid;
                    }
                }
            }
        }

        _logger.LogInformation("Loading names");
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, Name FROM Names";
            using var rdr = cmd.ExecuteReader();

            while (rdr.Read())
            {
                long id = rdr.GetInt64(0);
                _names[id] = rdr.GetString(1);
                _origNames[id] = _names[id];
            }
        }

        int num = 0;

        _logger.LogInformation("Loading systems");
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT EdsmId, SectorId, NameId, X, Y, Z, Info FROM SystemTable";

            using var rdr = cmd.ExecuteReader();

            while (rdr.Read())
            {
                var system = new SystemEntry
                {
                    SystemAddress = rdr.GetInt64(0),
                    SectorId = rdr.GetInt32(1),
                    NameId = rdr.GetInt64(2),
                    X = rdr.GetInt32(3),
                    Y = rdr.GetInt32(4),
                    Z = rdr.GetInt32(5),
                    Info = rdr.IsDBNull(6) ? 0 : rdr.GetInt32(6)
                };

                _systems[system.SystemAddress] = system;

                num++;

                if ((num % 1000) == 0)
                {
                    Console.Error.Write(".");

                    if ((num % 64000) == 0)
                    {
                        Console.Error.WriteLine($" {num}");
                    }

                    Console.Error.Flush();
                }
            }
        }

        Console.Error.WriteLine($" {num}");

        _logger.LogInformation("Loaded {num} systems", num);

        _logger.LogInformation("Loading permit systems");
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT edsmid FROM PermitSystems";

            using var rdr = cmd.ExecuteReader();

            while (rdr.Read())
            {
                _permitSystems.Add(rdr.GetInt64(0));
            }
        }

        _logger.LogInformation("Loaded {num} permit systems", _permitSystems.Count);
    }

    private static bool TrySplitProcgenName(ReadOnlySpan<char> systemname, [NotNullWhen(true)] out string? sectorname, out int mid, out int n2, out int masscode, bool caseSensitive = true)
    {
        Func<char, bool> isLetterUpper = caseSensitive ? char.IsAsciiLetterUpper : char.IsAsciiLetter;
        Func<char, char> toUpper = caseSensitive ? e => e : char.ToUpperInvariant;
        Func<char, char> toLower = caseSensitive ? e => e : char.ToLowerInvariant;

        var sn = systemname;

        int i = sn.Length - 1;

        if (i < 9) goto fail;                                   // a bc-d e0

        if (!char.IsAsciiDigit(sn[i])) goto fail;               // cepheus dark region a sector xy-z a1-[0]

        n2 = 0;
        int mult = 1;
        while (i > 8 && char.IsAsciiDigit(sn[i]))
        {
            n2 += (sn[i] - '0') * mult;
            i--;
            mult *= 10;
        }

        mid = 0;
        if (sn[i] == '-')                                       // cepheus dark region a sector xy-z a1[-]0
        {
            i--;

            int vend = i;
            mult = 1;
            while (i > 8 && char.IsAsciiDigit(sn[i]))           // cepheus dark region a sector xy-z a[1]-0
            {
                mid += (sn[i] - '0') * mult;
                i--;
                mult *= 10;
            }

            if (i == vend) goto fail;
        }

        mid *= 26 * 26 * 26;

        masscode = toLower(sn[i]) - 'a';
        if (masscode is < 0 or > 7) goto fail;                  // cepheus dark region a sector xy-z [a]1-0
        i--;
        if (sn[i] != ' ') goto fail;                            // cepheus dark region a sector xy-z[ ]a1-0
        i--;
        if (!isLetterUpper(sn[i])) goto fail;                   // cepheus dark region a sector xy-[z] a1-0
        mid += (toUpper(sn[i]) - 'A') * 26 * 26;
        i--;
        if (sn[i] != '-') goto fail;                            // cepheus dark region a sector xy[-]z a1-0
        i--;
        if (!isLetterUpper(sn[i])) goto fail;                   // cepheus dark region a sector x[y]-z a1-0
        mid += (toUpper(sn[i]) - 'A') * 26;
        i--;
        if (!isLetterUpper(sn[i])) goto fail;                   // cepheus dark region a sector [x]y-z a1-0
        mid += toUpper(sn[i]) - 'A';
        i--;
        if (sn[i] != ' ') goto fail;                            // cepheus dark region a sector[ ]xy-z a1-0
        sectorname = new string(systemname[..i]);               // [cepheus dark region a sector] xy-z a1-0
        return true;

    fail:
        sectorname = null;
        mid = 0;
        n2 = 0;
        masscode = 0;
        return false;
    }

    private long GetNameId(string name, long systemAddress)
    {
        _names[systemAddress] = name;
        return systemAddress;
    }

    private void ProcessSystemName(ref SystemEntry system, string name)
    {
        string? sectorname = null;

        if (TrySplitProcgenName(name, out string? regionname, out int mid, out int n2, out int masscode))
        {
            sectorname = regionname;
            (mid, int l1) = Math.DivRem(mid, 26);
            (mid, int l2) = Math.DivRem(mid, 26);
            (int n1, int l3) = Math.DivRem(mid, 26);

            system = system with
            {
                NameId = n2
                       + (n1 << 16)
                       + (masscode << 24)
                       + ((long)(l3 + 1) << 28)
                       + ((long)(l2 + 1) << 33)
                       + ((long)(l1 + 1) << 38)
                       + (1L << 47)
            };
        }
        else
        {
            string[] nameparts = name.Split(' ');

            if (nameparts.Length >= 2)
            {
                int dashpos = nameparts[^1].IndexOf('-');
                string num = dashpos >= 0 && nameparts[^1].Count(e => e == '-') == 1 ? nameparts[^1].Replace("-", "") : nameparts[^1];

                if (long.TryParse(num, out long v) && v < 0x3fffffffff)
                {
                    sectorname = string.Join(" ", nameparts[..^1]);
                    system = system with
                    {
                        NameId = v
                               + (1L << 46)
                               + ((long)(dashpos + 1) << 38)
                               + ((long)num.Length << 42)
                    };
                }
                else if (_surveys.Contains(nameparts[0]))
                {
                    sectorname = nameparts[0];
                    system = system with
                    {
                        NameId = GetNameId(string.Join(" ", nameparts[1..]), system.SystemAddress)
                    };
                }
                else
                {
                    sectorname = "NoSectorName";
                    system = system with
                    {
                        NameId = GetNameId(name, system.SystemAddress)
                    };
                }
            }
            else
            {
                sectorname = "NoSectorName";
                system = system with
                {
                    NameId = GetNameId(name, system.SystemAddress)
                };
            }
        }

        int gx = Array.BinarySearch(
            _gridX,
            (int)Math.Floor(((system.X / 128) + 19500) / 1000.0)
        ) + 1;

        int gz = Array.BinarySearch(
            _gridZ,
            (int)Math.Floor(((system.Z / 128) + 9500) / 1000.0)
        ) + 1;

        if (gx < 0)
        {
            gx = -gx;
        }

        if (gz < 0)
        {
            gz = -gz;
        }

        int gridid = (gz * 100) + gx;

        if (!_sectors.TryGetValue((sectorname.ToLowerInvariant(), gridid), out var sector))
        {
            int id = _sectorList.Keys.OrderByDescending(e => e).FirstOrDefault() + 1;

            if (id <= 0)
            {
                id = 1;
            }

            sector = new Sector(id, sectorname, gridid);
            _sectorList[id] = sector;
            _sectors[(sectorname.ToLowerInvariant(), gridid)] = sector;
        }

        system = system with { SectorId = sector.Id };
    }

    private static (int x, int y, int z) GetCoords(ref Utf8JsonReader jrdr)
    {
        int x = int.MinValue;
        int y = int.MinValue;
        int z = int.MinValue;

        while (jrdr.Read() && jrdr.TokenType != JsonTokenType.EndObject)
        {
            string? name = jrdr.GetString();
            jrdr.Read();

            switch ((name, jrdr.TokenType))
            {
                case ("x", JsonTokenType.Number): x = (int)Math.Floor((jrdr.GetDouble() * 128) + 0.5); break;
                case ("y", JsonTokenType.Number): y = (int)Math.Floor((jrdr.GetDouble() * 128) + 0.5); break;
                case ("z", JsonTokenType.Number): z = (int)Math.Floor((jrdr.GetDouble() * 128) + 0.5); break;
                default: throw new InvalidOperationException();
            }
        }

        return (x, y, z);
    }

    public void LoadNames(string csvpath)
    {
        Span<string> lines = File.ReadAllLines(csvpath);

        foreach (string line in lines[1..])
        {
            if (line.Split(',', 2) is [string name, string idStr] && int.TryParse(idStr, out int id))
            {
                _sectorNames[name] = id;
            }
        }
    }

    public void SaveNames(string csvpath)
    {
        using (var stream = File.Open(csvpath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            using var writer = new StreamWriter(stream);
            writer.WriteLine("ID,Name");
            foreach (var kvp in _sectorNames.OrderBy(e => e.Key))
            {
                writer.WriteLine($"{kvp.Value},{kvp.Key}");
            }
        }

        File.Move(csvpath + ".tmp", csvpath, true);
    }

    public string[] LoadSystems(string gzpath, int estSysCount)
    {
        var addsystems = new List<SystemEntry>(estSysCount - _systems.Count);
        var updsystems = new List<SystemEntry>();
        var badsystems = new List<(SystemEntry System, string Name, bool NeedsPermit, string Reason)>();
        var addPermits = new HashSet<long>();
        var delPermits = new HashSet<long>();
        int num = 0;
        var lastdate = DateTime.MinValue;

        using var stream = new GZipInputStream(File.Open(gzpath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);

        try
        {
            Memory<byte> span = buffer;
            int pos = 0;
            int end = 0;
            bool eof = false;
            int lastsectorid = _sectorList.Keys.OrderByDescending(e => e).FirstOrDefault();
            var nameids = _names.Keys.ToHashSet();

            end = stream.Read(span.Span);

            while (!eof || pos < end)
            {
                var line = span[pos..end];
                int endlpos = line.Span.IndexOf((byte)'\n');

                if (endlpos < 0 && pos != 0 && !eof)
                {
                    line.CopyTo(span);
                    end -= pos;
                    pos = 0;
                    int len = stream.Read(span.Span[end..]);

                    if (len == 0)
                    {
                        eof = true;
                    }

                    end += len;
                    line = span[pos..end];
                    endlpos = line.Span.IndexOf((byte)'\n');
                }

                if (pos == 0 && end == 0 && eof)
                {
                    break;
                }

                if (endlpos < 0)
                {
                    if (end == buffer.Length)
                    {
                        throw new NotSupportedException("Line too long");
                    }

                    endlpos = end;
                }

                line = line[..endlpos];

                if (line.Length > 4)
                {
#if DEBUG
                    string json = Encoding.UTF8.GetString(line.Span);
#endif

                    var jrdr = new Utf8JsonReader(line.Span, new JsonReaderOptions { AllowTrailingCommas = true });

                    jrdr.Read();

                    if (jrdr.TokenType != JsonTokenType.StartObject)
                    {
                        throw new InvalidOperationException();
                    }

                    string? sysname = null;
                    string? mainStar = null;
                    long sysaddr = 0;
                    int x = 0;
                    int y = 0;
                    int z = 0;
                    bool permit = false;
                    DateTime date = default;

                    while (jrdr.Read() && jrdr.TokenType != JsonTokenType.EndObject)
                    {
                        string? name = jrdr.GetString();
                        jrdr.Read();

                        switch ((name, jrdr.TokenType))
                        {
                            case ("id64", JsonTokenType.Number): sysaddr = jrdr.GetInt64(); break;
                            case ("name", JsonTokenType.String): sysname = jrdr.GetString(); break;
                            case ("coords", JsonTokenType.StartObject): (x, y, z) = GetCoords(ref jrdr); break;
                            case ("date", JsonTokenType.String) when jrdr.GetString() is string dateStr: date = DateTime.Parse(dateStr); break;
                            case ("updateTime", JsonTokenType.String) when jrdr.GetString() is string dateStr: date = DateTime.Parse(dateStr); break;
                            case ("needsPermit", JsonTokenType.True or JsonTokenType.False): permit = jrdr.GetBoolean(); break;
                            case ("mainStar", JsonTokenType.String): mainStar = jrdr.GetString(); break;
                        }
                    }

                    if (sysname != null)
                    {

                        var system = new SystemEntry
                        {
                            SystemAddress = sysaddr,
                            X = x,
                            Y = y,
                            Z = z,
                            Info = mainStar != null && _spanshToEDStar.TryGetValue(mainStar, out var edstar) ? (int)edstar : 0
                        };

                        if (date > lastdate)
                        {
                            lastdate = date;
                        }

                        int masscode = (int)(sysaddr & 7);
                        long tmpaddr = sysaddr >> 3;
                        int addrmult = 10 << masscode;
                        int addrz = z - (int)((((tmpaddr & (0x3fff >> masscode)) * addrmult) - 24105) * 128);
                        tmpaddr >>= 14 - masscode;
                        int addry = y - (int)((((tmpaddr & (0x1fff >> masscode)) * addrmult) - 40985) * 128);
                        tmpaddr >>= 13 - masscode;
                        int addrx = x - (int)((((tmpaddr & (0x3fff >> masscode)) * addrmult) - 49985) * 128);

                        if (_excludeSystems.Contains(sysaddr))
                        {
                            badsystems.Add((system, sysname, permit, "Known test / training system"));
                        }
                        else if (x == 0 && y == 0 && z == 0 && sysaddr != 10477373803)
                        {
                            badsystems.Add((system, sysname, permit, "System other than Sol at 0 / 0 / 0"));
                        }
                        else if (addrz < 0 || addrz > addrmult * 128 || addry < 0 || addry > addrmult * 128 || addrx < 0 || addrx > addrmult * 128)
                        {
                            badsystems.Add((system, sysname, permit, "Coordinates outside boxel"));
                        }
                        else
                        {
                            if (permit && !_permitSystems.Contains(sysaddr))
                            {
                                addPermits.Add(sysaddr);
                            }
                            else if (!permit && _permitSystems.Contains(sysaddr))
                            {
                                delPermits.Add(sysaddr);
                            }

                            ProcessSystemName(ref system, sysname);

                            if (!_systems.TryGetValue(system.SystemAddress, out var oldsys))
                            {
                                _systems[system.SystemAddress] = system;
                                addsystems.Add(system);
                            }
                            else if (system != oldsys)
                            {
                                _systems[system.SystemAddress] = system;
                                updsystems.Add(system);
                            }
                        }
                    }
                }

                pos += endlpos + 1;
                num++;

                if ((num % 1000) == 0)
                {
                    Console.Error.Write(".");

                    if ((num % 64000) == 0)
                    {
                        Console.Error.Write($" {num} [{addsystems.Count} adds, {updsystems.Count} updates, {badsystems.Count} bad]\n");
                    }

                    Console.Error.Flush();
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        Console.Error.WriteLine($" {num} [{addsystems.Count} adds, {updsystems.Count} updates, {badsystems.Count} bad]");

        _logger.LogInformation("Loaded {num} systems [{add} adds, {upd} updates, {bad} bad]", num, addsystems.Count, updsystems.Count, badsystems.Count);

        _logger.LogInformation("Sorting new sectors");

        var newsectors =
            _sectorList
                .Where(e => e.Key > 0)
                .OrderBy(e => e.Value.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        var sectormap = new Dictionary<int, int>();

        foreach (var kvp in newsectors)
        {
            var sector = kvp.Value;
            _sectorList.Remove(kvp.Key);
            
            if (!_sectorNames.TryGetValue(sector.Name, out int nameid))
            {
                nameid = _sectorNames.Values.OrderByDescending(e => e).FirstOrDefault() + 1;
                _sectorNames[sector.Name] = nameid;
            }

            sector = sector with { Id = -((nameid * 10000) + sector.GridId) };
            sectormap[kvp.Key] = sector.Id;
            _sectorList[sector.Id] = sector;
        }

        for (int i = 0; i < addsystems.Count; i++)
        {
            var system = addsystems[i];
            if (sectormap.TryGetValue(system.SectorId, out int newsectorid))
            {
                system = system with { SectorId = newsectorid };
                addsystems[i] = system;
                _systems[system.SystemAddress] = system;
            }
        }

        for (int i = 0; i < updsystems.Count; i++)
        {
            var system = updsystems[i];
            if (sectormap.TryGetValue(system.SectorId, out int newsectorid))
            {
                system = system with { SectorId = newsectorid };
                updsystems[i] = system;
                _systems[system.SystemAddress] = system;
            }
        }

        var updSectorIds = new List<SystemEntry>();

        foreach (var system in _systems.Values)
        {
            if (sectormap.TryGetValue(system.SectorId, out int newsectorid) && newsectorid != system.SectorId)
            {
                var updsystem = system with { SectorId = newsectorid };
                updSectorIds.Add(updsystem);
            }
        }

        foreach (var system in updSectorIds)
        {
            _systems[system.SystemAddress] = system;
        }

        var dbFiles = new List<string>();

        foreach (var selkvp in _selectors)
        {
            _logger.LogInformation("Saving database for selection {SelectionName}", selkvp.Key);

            HashSet<int> gridids;

            string[] grididlist = selkvp.Value.Split(',');

            gridids = grididlist.All(e => int.TryParse(e, out _))
                    ? [.. grididlist.Select(int.Parse)]
                    : [.. _sectorList.Values.Select(e => e.GridId).Distinct()];

            var sysids = _systems.Values.Where(e => _sectorList.TryGetValue(e.SectorId, out var sector) && gridids.Contains(sector.GridId)).Select(e => e.SystemAddress).ToHashSet();

            _logger.LogInformation("Saving sectors");
            using var conn = CreateConnection(selkvp.Key);
            conn.Open();
            using var txn = conn.BeginTransaction();

            var currentSectors = new HashSet<int>();

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "SELECT Id FROM Sectors";
                using var rdr = cmd.ExecuteReader();

                while (rdr.Read())
                {
                    currentSectors.Add(rdr.GetInt32(0));
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "INSERT INTO Sectors (Id, Name, GridId) VALUES (@Id, @Name, @GridId)";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);
                var nameparam = cmd.Parameters.Add("@Name", SqliteType.Text);
                var grididparam = cmd.Parameters.Add("@GridId", SqliteType.Integer);

                foreach (var sector in _sectorList.Values)
                {
                    if (!currentSectors.Contains(sector.Id) && gridids.Contains(sector.GridId))
                    {
                        idparam.Value = sector.Id;
                        nameparam.Value = sector.Name;
                        grididparam.Value = sector.GridId;
                        cmd.ExecuteNonQuery();
                        currentSectors.Add(sector.Id);
                    }
                }
            }

            _logger.LogInformation("Saving names");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "INSERT OR REPLACE INTO Names (Id, Name) VALUES (@Id, @Name)";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);
                var nameparam = cmd.Parameters.Add("@Name", SqliteType.Text);

                foreach (var (id, name) in _names)
                {
                    if (sysids.Contains(id) && (!_origNames.TryGetValue(id, out string? origname) || origname != name))
                    {
                        idparam.Value = id;
                        nameparam.Value = name;
                        cmd.ExecuteNonQuery();
                    }
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "DELETE FROM Names WHERE Id = @Id";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);

                foreach (long id in _names.Keys)
                {
                    if (!sysids.Contains(id))
                    {
                        idparam.Value = id;
                        cmd.ExecuteNonQuery();
                    }
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                int id = _sectorList.Keys.OrderByDescending(e => e).FirstOrDefault() + 1;

                if (id <= 0)
                {
                    id = 1;
                }

                cmd.Transaction = txn;
                cmd.CommandText = "INSERT OR REPLACE INTO Register (Id, ValueInt) VALUES (@Id, @Val)";
                cmd.Parameters.AddWithValue("@Id", "EDSMSectorIDNext");
                cmd.Parameters.AddWithValue("@Val", id);
                cmd.ExecuteNonQuery();
            }

            _logger.LogInformation("Adding systems");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "INSERT OR REPLACE INTO SystemTable (EdsmId, SectorId, NameId, X, Y, Z, Info) VALUES (@Id, @SectorId, @NameId, @X, @Y, @Z, @Info)";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);
                var sectoridparam = cmd.Parameters.Add("@SectorId", SqliteType.Integer);
                var nameidparam = cmd.Parameters.Add("@NameId", SqliteType.Integer);
                var xparam = cmd.Parameters.Add("@X", SqliteType.Integer);
                var yparam = cmd.Parameters.Add("@Y", SqliteType.Integer);
                var zparam = cmd.Parameters.Add("@Z", SqliteType.Integer);
                var infoparam = cmd.Parameters.Add("@Info", SqliteType.Integer);

                num = 0;
                foreach (var system in addsystems)
                {
                    if (sysids.Contains(system.SystemAddress))
                    {
                        idparam.Value = system.SystemAddress;
                        sectoridparam.Value = system.SectorId;
                        nameidparam.Value = system.NameId;
                        xparam.Value = system.X;
                        yparam.Value = system.Y;
                        zparam.Value = system.Z;
                        infoparam.Value = system.Info == 0 ? DBNull.Value : system.Info;
                        cmd.ExecuteNonQuery();

                        num++;

                        if ((num % 1000) == 0)
                        {
                            Console.Error.Write(".");

                            if ((num % 64000) == 0)
                            {
                                Console.Error.WriteLine($" {num}");
                            }

                            Console.Error.Flush();
                        }
                    }
                }
            }

            Console.Error.WriteLine($" {num}");

            _logger.LogInformation("Added {num} systems", num);

            _logger.LogInformation("Updating systems");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "INSERT OR REPLACE INTO SystemTable (EdsmId, SectorId, NameId, X, Y, Z, Info) VALUES (@Id, @SectorId, @NameId, @X, @Y, @Z, @Info)";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);
                var sectoridparam = cmd.Parameters.Add("@SectorId", SqliteType.Integer);
                var nameidparam = cmd.Parameters.Add("@NameId", SqliteType.Integer);
                var xparam = cmd.Parameters.Add("@X", SqliteType.Integer);
                var yparam = cmd.Parameters.Add("@Y", SqliteType.Integer);
                var zparam = cmd.Parameters.Add("@Z", SqliteType.Integer);
                var infoparam = cmd.Parameters.Add("@Info", SqliteType.Integer);

                num = 0;

                foreach (var system in updsystems)
                {
                    if (sysids.Contains(system.SystemAddress))
                    {
                        idparam.Value = system.SystemAddress;
                        sectoridparam.Value = system.SectorId;
                        nameidparam.Value = system.NameId;
                        xparam.Value = system.X;
                        yparam.Value = system.Y;
                        zparam.Value = system.Z;
                        infoparam.Value = system.Info == 0 ? DBNull.Value : system.Info;
                        cmd.ExecuteNonQuery();

                        num++;

                        if ((num % 1000) == 0)
                        {
                            Console.Error.Write(".");

                            if ((num % 64000) == 0)
                            {
                                Console.Error.WriteLine($" {num}");
                            }

                            Console.Error.Flush();
                        }
                    }
                }
            }

            Console.Error.WriteLine($" {num}");

            _logger.LogInformation("Updated {num} systems", num);

            _logger.LogInformation("Deleting systems");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "DELETE FROM SystemTable WHERE EdsmId = @Id";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);

                num = 0;

                foreach (var system in updsystems)
                {
                    if (!sysids.Contains(system.SystemAddress))
                    {
                        idparam.Value = system.SystemAddress;
                        cmd.ExecuteNonQuery();

                        num++;

                        if ((num % 1000) == 0)
                        {
                            Console.Error.Write(".");

                            if ((num % 64000) == 0)
                            {
                                Console.Error.WriteLine($" {num}");
                            }

                            Console.Error.Flush();
                        }
                    }
                }
            }

            Console.Error.WriteLine($" {num}");

            _logger.LogInformation("Deleted {num} systems", num);

            _logger.LogInformation("Adding new permit systems");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "INSERT OR REPLACE INTO PermitSystems (edsmid) VALUES (@Id)";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);

                foreach (long sysaddr in addPermits)
                {
                    idparam.Value = sysaddr;
                    cmd.ExecuteNonQuery();
                }
            }

            _logger.LogInformation("Removing deleted permit systems");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "DELETE FROM PermitSystems WHERE edsmid = @Id";
                var idparam = cmd.Parameters.Add("@Id", SqliteType.Integer);

                foreach (long sysaddr in delPermits)
                {
                    idparam.Value = sysaddr;
                    cmd.ExecuteNonQuery();
                }
            }

            _logger.LogInformation("Creating indexes");

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "CREATE INDEX IF NOT EXISTS SystemsSectorName ON SystemTable (sectorId,nameid)";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "CREATE INDEX IF NOT EXISTS SystemsXZY ON SystemTable (x,z,y)";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "CREATE INDEX IF NOT EXISTS NamesName ON Names (Name)";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "CREATE INDEX IF NOT EXISTS SectorName ON Sectors (name)";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "CREATE INDEX IF NOT EXISTS SectorGridId ON Sectors (gridid)";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = txn;
                cmd.CommandText = "INSERT OR REPLACE INTO Register (Id, ValueString) VALUES (@Id, @Val)";
                cmd.Parameters.AddWithValue("@Id", "EDSMLastSystems");
                cmd.Parameters.AddWithValue("@Val", lastdate.ToString("s"));
                cmd.ExecuteNonQuery();
            }

            _logger.LogInformation("Committing");
            txn.Commit();

            dbFiles.Add(conn.DataSource);
        }

        return [.. dbFiles];
    }

    public void Run()
    {
        if (!Directory.Exists(_settings.BasePath))
        {
            Directory.CreateDirectory(_settings.BasePath);
        }

        string sysDumpPath = _settings.SystemsFileName ?? "systems.json.gz";

        if (!Path.IsPathRooted(sysDumpPath))
        {
            sysDumpPath = Path.Combine(_settings.BasePath, sysDumpPath);
        }

        string namesPath = _settings.NamesFileName ?? "EDDSystem-Names.csv";

        if (!Path.IsPathRooted(namesPath))
        {
            namesPath = Path.Combine(_settings.BasePath, namesPath);
        }

        if (!File.Exists(sysDumpPath) && _settings.SystemsURL != null)
        {
            sysDumpPath = Path.Combine(_settings.BasePath, "systems.json.gz");
            _logger.LogInformation("Downloading systems dump from {url}", _settings.SystemsURL);
            using var client = _httpClientFactory.CreateClient();
            using var stream = client.GetStreamAsync(_settings.SystemsURL).GetAwaiter().GetResult();
            using var fileStream = File.Create(sysDumpPath);
            stream.CopyTo(fileStream);
        }

        int estSysCount = GetEstimatedSystemsCount(_settings, sysDumpPath);

        if (File.Exists(namesPath))
        {
            LoadNames(namesPath);
        }

        _logger.LogInformation("Initializing DB");

        Init(estSysCount);

        _logger.LogInformation("Processing systems dump");

        string[] dbFiles = LoadSystems(sysDumpPath, estSysCount);

        SaveNames(namesPath);

        var copyFiles = new List<string>();

        foreach (string dbFile in dbFiles)
        {
            switch (_settings.CompressionMethod)
            {
                case null or "":
                    copyFiles.Add(dbFile);
                    break;

                case "gz" or "gzip":
                    _logger.LogInformation("Compressing {dbfile} to {dbfile}.gz", dbFile, dbFile);

                    using (var input = File.Open(dbFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        using var output = File.Open(dbFile + ".gz.tmp", FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                        output.SetLength(0);
                        using var gzip = new GZipOutputStream(output);
                        input.CopyTo(gzip);
                    }

                    File.Move(dbFile + ".gz.tmp", dbFile + ".gz", true);
                    copyFiles.Add(dbFile + ".gz");
                    break;

                case "bz2" or "bzip2":
                    _logger.LogInformation("Compressing {dbfile} to {dbfile}.bz2", dbFile, dbFile);

                    using (var input = File.Open(dbFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        using var output = File.Open(dbFile + ".bz2.tmp", FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                        output.SetLength(0);
                        using var bzip2 = new BZip2OutputStream(output);
                        input.CopyTo(bzip2);
                    }

                    File.Move(dbFile + ".bz2.tmp", dbFile + ".bz2", true);
                    copyFiles.Add(dbFile + ".bz2");
                    break;

                case "xz" or "xzip":
                    _logger.LogInformation("Compressing {dbfile} to {dbfile}.xz", dbFile, dbFile);

                    using (var output = File.Open(dbFile + ".xz.tmp", FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                    {
                        var startInfo = new ProcessStartInfo
                        {
                            FileName = "xz",
                            ArgumentList = { "--compress", "--keep", "--stdout", "--force", dbFile },
                            RedirectStandardInput = false,
                            RedirectStandardOutput = true,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };

                        using var proc = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start xz process");
                        proc.StandardOutput.BaseStream.CopyTo(output);
                        proc.WaitForExit();
                    }

                    File.Move(dbFile + ".xz.tmp", dbFile + ".xz", true);
                    copyFiles.Add(dbFile + ".xz");

                    break;

                case "lzma":
                    _logger.LogInformation("Compressing {dbfile} to {dbfile}.lzma", dbFile, dbFile);

                    using (var output = File.Open(dbFile + ".lzma.tmp", FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                    {
                        var startInfo = new ProcessStartInfo
                        {
                            FileName = "lzma",
                            ArgumentList = { "--compress", "--keep", "--stdout", "--force", dbFile },
                            RedirectStandardInput = false,
                            RedirectStandardOutput = true,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };

                        using var proc = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start lzma process");
                        proc.StandardOutput.BaseStream.CopyTo(output);
                        proc.WaitForExit();
                    }

                    File.Move(dbFile + ".lzma.tmp", dbFile + ".lzma", true);
                    copyFiles.Add(dbFile + ".lzma");

                    break;

                case "7z" or "7zip":
                {
                    _logger.LogInformation("Compressing {dbfile} to {dbfile}.7z", dbFile, dbFile);

                    var startInfo = new ProcessStartInfo
                    {
                        FileName = "7z",
                        ArgumentList = { "a", "-t7z", "-bd", "-y", dbFile + ".7z.tmp", dbFile },
                        RedirectStandardInput = false,
                        RedirectStandardOutput = false,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    using (var proc = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start 7z process"))
                    {
                        proc.WaitForExit();
                    }

                    File.Move(dbFile + ".7z.tmp", dbFile + ".7z", true);
                    copyFiles.Add(dbFile + ".7z");
                    break;
                }
            }
        }

        foreach (var dest in _settings.CopyTo)
        {
            if (!string.IsNullOrEmpty(dest.Destination))
            {
                if (dest.UseSCP || dest.UseRsync)
                {
                    var startInfo = new ProcessStartInfo
                    {
                        FileName = dest.UseSCP ? "scp" : "rsync",
                        RedirectStandardInput = false,
                        RedirectStandardOutput = false,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    if (dest.CopyExtraArguments != null)
                    {
                        foreach (string arg in dest.CopyExtraArguments)
                        {
                            startInfo.ArgumentList.Add(arg);
                        }
                    }

                    foreach (string file in copyFiles)
                    {
                        startInfo.ArgumentList.Add(file);
                    }

                    startInfo.ArgumentList.Add(dest.Destination);

                    _logger.LogInformation("Copying files to {dest} using {method}", dest.Destination, dest.UseSCP ? "scp" : "rsync");
                    using var proc = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start process");
                    proc.WaitForExit();
                }
                else
                {
                    _logger.LogInformation("Copying files to {dest}", dest.Destination);

                    foreach (string file in copyFiles)
                    {
                        string destfile = Path.Combine(dest.Destination, Path.GetFileName(file));
                        File.Copy(file, destfile, true);
                    }
                }
            }
        }

        _logger.LogInformation("Done");
    }
}
