using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Titles;

public sealed partial class TitleParser
{
    private static readonly Regex RxSeasonEpisode = new(@"(?i)\bS(?<s>(?:19|20)\d{2}|\d{1,2})\s*E(?<e>\d{1,4})(?:v\d+)?(?:E(?<e2>\d{1,4})(?:v\d+)?|-(?<e2>\d{1,4})(?:v\d+)?)?\b", RegexOptions.Compiled);
    private static readonly Regex RxAltSeasonEpisode = new(@"(?i)\b(?<s>\d{1,2})x(?<e>\d{1,4})(?:v\d+)?(?:-(?<e2>\d{1,4})(?:v\d+)?)?\b", RegexOptions.Compiled);
    private static readonly Regex RxSeasonOnly = new(@"(?i)\bS(?<s>\d{1,2})(?=\b|MULTI\d*\b|INT[ÉE]GRALE\b)", RegexOptions.Compiled);
    private static readonly Regex RxSeasonWord = new(@"(?i)\b(season|saison)[\s._-]*(?<s>\d{1,2})\b", RegexOptions.Compiled);
    private static readonly Regex RxSeasonDisc = new(@"(?i)\bS(?<s>\d{1,2})D(?<d>\d{1,2})\b", RegexOptions.Compiled);
    private static readonly Regex RxEpisodeOnly = new(@"(?i)\bE(?<e>\d{1,4})(?<revision>v\d+)?\b", RegexOptions.Compiled);
    private static readonly Regex RxAirDateYmd = new(@"\b(?<y>19\d{2}|20\d{2})[._/ -](?<m>\d{1,2})[._/ -](?<d>\d{1,2})\b", RegexOptions.Compiled);
    private static readonly Regex RxAirDateDmy = new(@"\b(?<d>\d{1,2})[._/ -](?<m>\d{1,2})[._/ -](?<y>19\d{2}|20\d{2})\b", RegexOptions.Compiled);
    private static readonly Regex RxYear = new(@"\b(19\d{2}|20\d{2})\b", RegexOptions.Compiled);
    private static readonly Regex RxYearLangGlue = new(
        @"(?i)\b(?<year>19\d{2}|20\d{2})(?<tag>multi\d*|dual|vff|vfq|vfi|vf\d*|vostfr|vost|vof|truefrench|subfrench|french|fr|eng|english|vo|complete|integrale|intégrale|intergale|collection|pack)\b",
        RegexOptions.Compiled);
    private static readonly Regex RxYearRange = new(@"\b(19\d{2}|20\d{2})\s*-\s*(19\d{2}|20\d{2})\b", RegexOptions.Compiled);
    private static readonly Regex RxRes = new(@"(?i)\b(2160p|1080p|1080i|720p|480p|4k)\b", RegexOptions.Compiled);
    private static readonly Regex RxGameReleaseGroup = new(@"[-_]\s*[A-Za-z0-9_]{2,25}\s*$", RegexOptions.Compiled);
    private static readonly Regex RxGameVersion = new(@"(?i)[._+-]?(v|ver|version)[._-]?\d+(?:[._-]\d+){0,5}[a-z]?", RegexOptions.Compiled);
    private static readonly Regex RxGameVersionNaked = new(@"[._+-]?\d+(?:\.\d+){1,}(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameBuild = new(@"(?i)[._+-]?(build|rev|revision)[._-]?\d+(?:[._-]\d+)*", RegexOptions.Compiled);
    private static readonly Regex RxGameSlashBuild = new(@"\s*/\s*\d*\s*build\s*\d*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RxGameUpdate = new(@"(?i)[._+-]?(update|hotfix|patch|aio)(?:[._-]?\d+(?:[._-]\d+)*)?", RegexOptions.Compiled);
    private static readonly Regex RxGameLang = new(@"(?i)(?:^|[._+\-])(multi\d*|multilingual|eng|english|anglais|french|fr|german|ger|de|spanish|spa|es|italian|ita|it|russian|rus|ru|japanese|jap|jp|chinese|chn|chi|cn|korean|kor|kr|polish|pol|pl|portuguese|por|pt|brazilian|dutch|dut|nl|swedish|swe|czech|cze|hungarian|hun|turkish|tur|arabic|ara|thai|vietnamese|viet|norwegian|nor|danish|dan|finnish|fin|vf|vff|vfq|vfi|vostfr|vo|truefrench|subfrench)(?=[._+\-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGamePlatform = new(@"(?i)(?:^|[._+\-:])(pc|winmac|macwin|linux|lin|macos|mac|osx|win|windows|x64|x86|win64|win32|amd64|portable|gog|steam|epic|origin|uplay|egs|iso|drm[._-]?free|switch|ps[45]|xbox|nsw)(?=[._+\-:]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameRepack = new(@"(?i)(?:^|[._+\-:])(repack|rip|proper|internal|read[._-]?nfo|nfo[._-]?fix|incl[._-]?dlc|crack[._-]?fix|crack|preactive[d]?)(?=[._+\-:]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameScene = new(@"(?i)(?:^|[._+\-:])(fitgirl|elamigos|dodi|rune|skidrow|codex|plaza|flt|tenoke|prophet|cpy|steampunks|darksiders|reloaded|razor1911|hoodlum|fairlight|empress|goldberg|i[_-]?know|notag|noteam|mephisto|k49n|kron4ek|lain|anadius|max\d+|razordox|ali213|3dm|tinyiso|kaos|chronos)(?=[._+\-:]|$)", RegexOptions.Compiled);
    // These distribution signatures qualify only after a work title, at its end.
    private static readonly Regex RxGameTerminalScene = new(
        @"(?<=\S)-(?<group>voices38)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex RxGameAnniversaryEdition = new(@"(?i)[._+-]?\d+[._-]?(year|th|nd|rd|st)?[._-]?anniversary[._-]?edition", RegexOptions.Compiled);
    private static readonly Regex RxGameDigitalDeluxeEdition = new(@"(?i)[._+-]?digital[._+-]?deluxe[._+-]?edition(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameEditionFull = new(@"(?i)[._+-]?(gold|goty|game[._-]?of[._-]?the[._-]?year|complete|deluxe|ultimate|definitive|collector'?s?|digital|premium|special|enhanced|anniversary|legendary|standard|limited|remastered|remake|hd|4k|super|mega|extreme)[._+-]?edition(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameEditionShort = new(@"(?i)[._+-]?(remastered|remake|hd[._-]?remaster)(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameDLC = new(@"(?i)[._+-]?(\d+[._+-]?)?dlcs?(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameAllDLC = new(@"(?i)[._+-]?all[._+-]?dlcs?", RegexOptions.Compiled);
    private static readonly Regex RxGameBonus = new(@"(?i)[._+-]?(?:\d+[._+-]?)?bonus[._+-]?(content|pack|wallpapers?|soundtracks?|osts?|artbook)?(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameOst = new(@"(?i)(?:^|[._+\-:])(?:\d+[._+\-]?)?(?:bonus[._+\-]?)?(osts?|soundtracks?)(?=[._+\-:]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameSupporterPack = new(@"(?i)(?:^|[._+\-:])supporter[._+\-]?pack(?=[._+\-:]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameSeasonPass = new(@"(?i)[._+-]?season[._+-]?pass", RegexOptions.Compiled);
    private static readonly Regex RxGameMode = new(@"(?i)(?:^|[._+\-:])(multiplayer|singleplayer|co[._-]?op|coop|lan)(?=[._+\-:]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameEarlyAccess = new(@"(?i)[._+-]?(early[._+-]?access|ea|alpha|beta|demo|trial|preview)(?=[._+-]|$)", RegexOptions.Compiled);
    private static readonly Regex RxGameBuildNum = new(@"[._+-]?\d{6,}", RegexOptions.Compiled);
    private static readonly Regex RxSeriesPackWords = new(
        @"(?i)\b(integrale|intégrale|intergale|integral|intégral|complete|collection|pack|coffret|box\s*set|boxset|anthology|anthologie|saga|trilogie|quadrilogie|tetralogie|duologie|hexalogie|pentalogie|remastered|remaster|restored|repack)\b",
        RegexOptions.Compiled);
    // Literal spellings share one case-insensitive lookup. Context-only entries
    // can connect an established sequence but cannot create a title boundary.
    private sealed record VideoMarker(string Kind, string? Value = null, bool Context = false, string? Projection = null);

    private static readonly System.Collections.Frozen.FrozenDictionary<string, VideoMarker> VideoMarkers =
        BuildVideoMarkers().ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, VideoMarker> BuildVideoMarkers()
    {
        var markers = new Dictionary<string, VideoMarker>(StringComparer.OrdinalIgnoreCase);
        Add(new("service"), "AMZN DSNP M6P TF1P ADN CR ATV NTFLX NF CNLP PAPR IT TVING FTV HMAX MUBI DISNEY");
        Add(new("flag"), "SD SDR AD PCM BD LC NVENC FULL UHD HYBRID CUSTOM EXTENDED REMASTERED RESTORED HDR10PLUS HDR10P DV DOVI P7 SBS REMUX PAL NTSC SECAM MKV MP4 AVI");
        Add(new("flag", Context: true), "REPACK ISO MPEG4 VOSTF CRITERION HSBS WEDL");
        Add(new("flag", Context: true), "3D");
        Add(new("language", Context: true), "VOSTA");
        Add(new("video", "BluRay", Projection: "source"), "BDMV");
        Add(new("video", "WEB", Projection: "source"), "WEB WEBMUX");
        Add(new("video", "HDRip", Projection: "source"), "HDRIP");
        Add(new("video", "XviD", Projection: "codec"), "XVID");
        Add(new("video", "DivX", Projection: "codec"), "DIVX DIVX5");
        Add(new("video", "SDTV", Projection: "source"), "SDTV");
        markers.Add("DOLBY VISION", new("flag"));
        markers.Add("MPEG AUDIO", new("video"));

        // Context-only extensions, services and release markers cannot anchor
        // a suffix. Projectable aliases carry their field and canonical value.
        Add(new("codec-hint", "H.263"), "H263|X263", '|');
        Add(new("codec-hint", "MPEG2"), "H262|MPG2|X262", '|');
        Add(new("codec-hint", "VP7"), "VP7", '|');
        Add(new("codec-hint", "VP8"), "VP8|VP80", '|');
        Add(new("codec-hint", "VP9"), "VP9", '|');
        Add(new("codec-hint", "VVC"), "h266|VVC|x266", '|');
        Add(new("codec-hint", "XviD"), "XvidHD", '|');
        Add(new("codec-hint", "x264"), "MPEG4AVC", '|');
        Add(new("codec-hint", "x265"), "HEVC10|HEVC10bit", '|');
        Add(new("extension"), "3g2|3gp|3gp2|asf|flv|m2ts|m4v|mk3d|mov|mpeg|mpg|ogm", '|');
        Add(new("extension"), "ogv|rm|vob|webm|wmv", '|');
        Add(new("extra"), "2in1|AC3LD|AC3MD|AC3x2|AI Upscaled|AIUP|AIUPS|AIUS|Audio Description|BD-RM|BD100|BD25", '|');
        Add(new("extra"), "BD3D|BD5|BD50|BD66|BD9|BDMux|BDR|Black and White|BluRay3D|brazilian|BRMux|castellano", '|');
        Add(new("extra"), "català|Clean Audio|Colorized|COMMENTARY|custom sub|custom subbed|custom subs|DD Plus|DDPA|Dirfix|DLMux|DOCU", '|');
        Add(new("extra"), "DOKU|Dolby Digital Plus|Dolby Vision Profile 8|DolbyDigital|DSR|DTH|DTS Lossless|DTS Lossy|DTS-ES|DTS-HD HR|DTS-HD Master|DTS-HRA", '|');
        Add(new("extra"), "DTS-XLL|DTS:X|Dual Audio|dubbed|dublado|DVB|DVDMux|DXVA|EAC360|espanol|espanol castellano|español", '|');
        Add(new("extra"), "español castellano|esub|esubs|EXTENDED CUT|fansub|Fastsub|FLACx2|FLACx3|flemish|français|FSBS|greek", '|');
        Add(new("extra"), "Half OU|Half-SBS|HARDCODED|hardsub|HDDVD|HFR|Hi10|Hi10P|Hi422P|Hi444PP|HiP|HLG", '|');
        Add(new("extra"), "HOU|HQ Clean Audio|IMAX Enhanced|Iris2|LAME|LASERDISC|legenda|legendado|legendas|Line Dubbed|LPCM|Masters of Cinema", '|');
        Add(new("extra"), "Mic Dubbed|mono|Monochrome|MP2|NCED|NCOP|Nfofix|OAR|PPV|PQ|PreDVD|Prooffix", '|');
        Add(new("extra"), "ptbr|QAACx2|RawHD|Regrade|Regraded|Sing Along|soft subs|soft subtitles|stereo|subbed|subforced|SUBFR", '|');
        Add(new("extra"), "SUBFRA|subs|subtitle|subtitles|subtitulado|SVC|swissgerman|Triple Audio|TVDub|Uncensored|Uncut|Unrated", '|');
        Add(new("extra"), "UPS4K|Upscaled|Upscaling|UPSFHD|UPSHD|UPSUHD|VFB|VFR|VHS|Vinegar Syndrome|VinSyn|VOD", '|');
        Add(new("extra"), "VOQ|Vorbis|YUV420P10", '|');
        Add(new("revision"), "PROPER2|PROPER3|REAL PROPER|REAL REPACK|REPACK2|REPACK3|RERIP|RERIP2", '|');
        Add(new("source-hint", "BluRay"), "BDISO|BDLight|BluRayUltra|BRDISK|BRREMUX|FullBluRay|MBluRay|UHD100|UHD25|UHD2BD|UHD50|UHD66", '|');
        Add(new("source-hint", "BluRay"), "UHDBD|UHDBDRip|UHDREMUX|UltraBluRay", '|');
        Add(new("source-hint", "CAM"), "CAM|CAMRip|HDCAM|HDCAMRip|HQCAM|NEWCAM", '|');
        Add(new("source-hint", "DSRRip"), "DSRRip|WSDSR", '|');
        Add(new("source-hint", "DVD"), "DVD5|DVD9|VIDEO-TS", '|');
        Add(new("source-hint", "DVDScreener"), "DVDSCR|DVDSCREENER", '|');
        Add(new("source-hint", "HDTV"), "AHDTV|HDTVRip|TVHDRip", '|');
        Add(new("source-hint", "LaserDiscRip"), "LASERDISCRip|LDRip", '|');
        Add(new("source-hint", "PPVRip"), "PPVRip", '|');
        Add(new("source-hint", "SATRip"), "SATRips", '|');
        Add(new("source-hint", "PDTV"), "PDTV");
        Add(new("source-hint", "Workprint"), "Workprint");
        Add(new("source-hint", "SDTV"), "SDTVRip", '|');
        Add(new("source-hint", "TVRip"), "TVRipHD|TVRips", '|');
        Add(new("source-hint", "Telecine"), "HDTC|HDTELECINE|TELECINE", '|');
        Add(new("source-hint", "Telesync"), "HDTELESYNC|HDTS|HDTSRip|TELESYNC|TELESYNCH", '|');
        Add(new("source-hint", "VHSRip"), "VHSRip", '|');
        Add(new("source-hint", "VODRip"), "VODRip", '|');
        Add(new("source-hint", "WEB"), "WEBHD|WEBUHD", '|');
        Add(new("source-hint", "WEB-DL"), "DLWEB|WEBDLMux|WEBDLRip", '|');
        Add(new("web-service"), "4OD|9NOW|A&E|AJAZ|ALL4|AmazonHD|AmazonSD|AMBC|AMC|AMZN-CBR|ANLB|ANPL", '|');
        Add(new("web-service"), "APTV|ARD|ATK|ATVP|AUBC|BCORE|BKPL|BLU|BNGE|BOOM|BRAV|CBC", '|');
        Add(new("web-service"), "CBS|CCGC|CHGD|CMAX|CMT|CNBC|CORE|CPNG|CRAV|CRiT|CRKL|CSPN", '|');
        Add(new("web-service"), "CTV|CUR|CWS|DCU|DDY|DHF|DISC|DisneyHD|DOCC|DPLY|DramaFever|DSCP", '|');
        Add(new("web-service"), "DSKI|DSNPHS|DSNY|EPIX|ESPN|ESQ|ETTV|ETV|FAH|FAM|FAND|FANDOR", '|');
        Add(new("web-service"), "FBWatch|FDNG|FJR|FOD|FOXP|friDay|FUNi|Funimation|FXTL|FYI|GLBL|GLOB", '|');
        Add(new("web-service"), "Hami|HamiVideo|HBO Max|HBOM|HBOMaxHD|HGTV|HIST|HLMK|HoiChoi|HTSR|HULU|IFC", '|');
        Add(new("web-service"), "IFX|IMF|INA|iPlayer|IQIY|iQIYI|iTunes|iTunesHD|ITV|ITVX|KCW|KKTV", '|');
        Add(new("web-service"), "KNOW|KOCOWA|LINETV|MaxdomeHD|MBC|MBCVOD|MNBC|MTOD|MY5|MyTVSuper|NATG|NBC", '|');
        Add(new("web-service"), "Netflix|NetflixHD|NetflixUHD|NFB|NFLN|NICK|NICKAPP|Nickelodeon|NRK|ODK|OnDemandKorea|OPTO", '|');
        Add(new("web-service"), "OVID|ParamountPlus|PBS|PBSK|PCOK|Peacock|PLUZ|PMNP|PMTP|POGO|RKTN|ROKU", '|');
        Add(new("web-service"), "RTE|RUUTU|SeeSo|SESO|SHMI|SHO|SNET|SPIK|SPKE|SPRT|STAN|STRP", '|');
        Add(new("web-service"), "STZ|SVT|SWER|SYFY|TBS|TFOU|TUBI|TVer|TVL|TVNZ|U-NEXT|UKTV", '|');
        Add(new("web-service"), "UNIV|USAN|VDL|VH1|Videoland|VIKI|VLCT|VMEO|VRV|WETV|WME|WNET", '|');
        Add(new("web-service"), "WWEN|YHOO|YKW|YOUKU|ZDF", '|');
        return markers;

        void Add(VideoMarker marker, string spellings, char separator = ' ')
        {
            foreach (var spelling in spellings.Split(separator))
                markers.Add(spelling, marker);
        }
    }

    private static readonly (Regex rx, string value)[] Sources =
    {
        (new Regex(@"(?i)\bWEB[- .]?DL\b", RegexOptions.Compiled), "WEB-DL"),
        (new Regex(@"(?i)\bWEB[- .]?RIP\b", RegexOptions.Compiled), "WEBRip"),
        (new Regex(@"(?i)\bBLU[- .]?RAY(?:[- .]?RIP)?\b|\bB[DR][- .]?RIP\b", RegexOptions.Compiled), "BluRay"),
        (new Regex(@"(?i)\bWEB[- .]?CAP\b", RegexOptions.Compiled), "WEBCap"),
        (new Regex(@"(?i)\bSAT[- .]?RIP\b", RegexOptions.Compiled), "SATRip"),
        (new Regex(@"(?i)\bHDTV\b", RegexOptions.Compiled), "HDTV"),
        (new Regex(@"(?i)\bTVRIP\b", RegexOptions.Compiled), "TVRip"),
        (new Regex(@"(?i)\bHD-?DVD[- .]?RIP\b", RegexOptions.Compiled), "HDDVDRip"),
        (new Regex(@"(?i)\bDVD[- .]?RIP\b", RegexOptions.Compiled), "DVDRip"),
        (new Regex(@"(?i)\bFULL\s*DVD\b", RegexOptions.Compiled), "DVD"),
        (new Regex(@"(?i)\bDVD\b", RegexOptions.Compiled), "DVD"),
    };

    private static readonly (Regex rx, string value)[] Codecs =
    {
        (new Regex(@"(?i)\bx265\b|\bhevc\b|\bh[ .]?265\b", RegexOptions.Compiled), "x265"),
        (new Regex(@"(?i)\bx264\b|\bavc\b|\bh[ .]?264\b", RegexOptions.Compiled), "x264"),
        (new Regex(@"(?i)\bav1\b", RegexOptions.Compiled), "AV1"),
        (new Regex(@"(?i)\bmpeg-?2\b", RegexOptions.Compiled), "MPEG2"),
        (new Regex(@"(?i)\bac3\b", RegexOptions.Compiled), "AC3"),
    };

}
