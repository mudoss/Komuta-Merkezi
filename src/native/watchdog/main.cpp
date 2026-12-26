// GkWatchdog: ana uygulamadan bağımsız kurtarma süreci.
//   --guard <pid> : uygulama, doğrulanmamış bir ayar uygulanırken kapanırsa son kararlı ayarı geri yükler
//   --boot        : Windows açılışında (görev zamanlayıcı, SYSTEM) önce güvenli ayarı geri yükler;
//                   doğrulanmış açılış profili varsa onu 90 sn izleyerek uygular
// Durum dosyaları %ProgramData%\GpuKontrol altındadır (status.ini, stable<N>.ini, startup<N>.ini).
#include <windows.h>
#include <shlobj.h>
#include <map>
#include <string>
#include <fstream>
#include <vector>
#include "../gpu/gkgpu.h"
using std::string;
typedef std::map<string, string> Ini;

static string g_dir;
static Ini Load(const string& f) {
    Ini m; std::ifstream in(g_dir + "\\" + f); string l;
    while (std::getline(in, l)) { size_t e = l.find('='); if (e != string::npos) m[l.substr(0, e)] = l.substr(e + 1); }
    return m;
}
static void Save(const string& f, const Ini& m) { // önce geçici dosya, sonra yer değiştirme: yarım yazım olmaz
    string tmp = g_dir + "\\" + f + ".tmp";
    { std::ofstream o(tmp, std::ios::trunc); for (auto& kv : m) o << kv.first << '=' << kv.second << "\n"; }
    MoveFileExA(tmp.c_str(), (g_dir + "\\" + f).c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH);
}
static int Int(const Ini& m, const char* k, int d = 0) { auto i = m.find(k); return i == m.end() ? d : atoi(i->second.c_str()); }

// Ini -> GkState + hangi alanların dosyada bulunduğu (mask)
static int ToState(const Ini& m, GkState& s) {
    memset(&s, 0, sizeof(s)); int mask = 0;
    auto has = [&](const char* k) { return m.count(k) > 0; };
    if (has("minClock")) { s.minClock = Int(m, "minClock"); mask |= GK_MIN_CLOCK; }
    if (has("maxClock")) { s.maxClock = Int(m, "maxClock"); mask |= GK_MAX_CLOCK; }
    if (has("voltage")) { s.voltage = Int(m, "voltage"); mask |= GK_VOLTAGE; }
    if (has("vramClock")) { s.vramClock = Int(m, "vramClock"); mask |= GK_VRAM_CLOCK; }
    if (has("powerLimit")) { s.powerLimit = Int(m, "powerLimit"); mask |= GK_POWER; }
    if (has("zeroRpm")) { s.zeroRpm = Int(m, "zeroRpm"); mask |= GK_ZERO_RPM; }
    if (has("tempLimit")) { s.tempLimit = Int(m, "tempLimit"); mask |= GK_TEMP_LIMIT; }
    if (has("lockClock")) { s.lockClock = Int(m, "lockClock"); mask |= GK_LOCK_CLOCK; }
    s.fanCount = Int(m, "fanCount");
    if (s.fanCount > 0 && s.fanCount <= GK_FAN_POINTS) {
        for (int i = 0; i < s.fanCount; i++) { s.fanTemp[i] = Int(m, ("fanTemp" + std::to_string(i)).c_str()); s.fanSpeed[i] = Int(m, ("fanSpeed" + std::to_string(i)).c_str()); }
        mask |= GK_FAN_CURVE;
    }
    return mask;
}

static void MarkFailed(Ini& st, const string& name, const char* reason) {
    st["pending"] = "0"; st["bootPending"] = "0";
    st["failedName"] = name; st["failedReason"] = reason; st["failedNotified"] = "0";
}
// Son kararlı ayar varsa onu, yoksa sürücü varsayılanlarını uygular.
static void Restore(int gpu) {
    Ini stable = Load("stable" + std::to_string(gpu) + ".ini");
    GkState s; int mask = stable.empty() ? 0 : ToState(stable, s);
    if (mask == 0 || gk_apply(gpu, &s, mask) != 0) gk_reset(gpu);
}
static bool WaitGpu(int seconds) {
    for (int t = 0; t <= seconds; t += 3) { if (gk_init() > 0) return true; Sleep(3000); }
    return false;
}

static int Guard(DWORD pid) {
    HANDLE once = CreateMutexA(nullptr, TRUE, "Global\\GpuKontrol.Guard");
    if (GetLastError() == ERROR_ALREADY_EXISTS) return 0;
    HANDLE p = OpenProcess(SYNCHRONIZE, FALSE, pid);
    ULONGLONG pendingSince = 0;
    for (;;) {
        bool dead = !p || WaitForSingleObject(p, 2000) == WAIT_OBJECT_0;
        Ini st = Load("status.ini");
        bool pending = Int(st, "pending") == 1;
        if (pending && !pendingSince) pendingSince = GetTickCount64();
        if (!pending) pendingSince = 0;
        bool stuck = pending && GetTickCount64() - pendingSince > 180000; // doğrulama 3 dk'da bitmeliydi
        if (pending && (dead || stuck)) {
            if (WaitGpu(30)) Restore(Int(st, "pendingGpu"));
            MarkFailed(st, st["pendingName"], dead ? "Uygulama ayar doğrulanırken beklenmedik şekilde kapandı" : "Ayar doğrulaması tamamlanamadı");
            Save("status.ini", st);
        }
        if (dead && Int(st, "softFan") == 1) {   // yazılımsal fan döngüsü çalışırken uygulama kapandı: fanı otomatiğe döndür
            int g = Int(st, "softFanGpu");
            if (WaitGpu(30)) { GkState d; if (gk_read(g, &d, 1) == 0 && d.fanCount > 0) gk_apply(g, &d, GK_FAN_CURVE); }
            st = Load("status.ini"); st["softFan"] = "0"; Save("status.ini", st);
        }
        if (dead) break;
    }
    gk_shutdown();
    return 0;
}

static int Boot() {
    Ini st = Load("status.ini");
    if (Int(st, "softFan") == 1) { st["softFan"] = "0"; Save("status.ini", st); }   // önceki oturumdan kalan bayrak
    int gpu = Int(st, "pendingGpu");
    bool bad = Int(st, "pending") == 1 || Int(st, "bootPending") == 1;
    if (bad) {
        // Önceki oturumda doğrulanmamış bir ayar vardı ve sistem düzgün kapanmadı/yeniden başladı.
        if (WaitGpu(120)) Restore(gpu);
        MarkFailed(st, Int(st, "bootPending") == 1 ? st["startupName"] : st["pendingName"], "Önceki oturumda ayar doğrulanamadı; güvenli ayarlar geri yüklendi");
        if (Int(st, "bootPending") == 1 || st["failedName"] == st["startupName"]) st["startupEnabled"] = "0";
        Save("status.ini", st);
        return 0;
    }
    // Açılışta uygulanacak profil: yalnızca daha önce doğrulanmış (kararlı) bir profil olabilir.
    if (Int(st, "startupEnabled") != 1) return 0;
    Ini prof = Load("startup" + std::to_string(gpu) + ".ini"); GkState s; int mask = ToState(prof, s);
    if (mask == 0 || !WaitGpu(120)) return 0;
    st["bootPending"] = "1"; Save("status.ini", st);   // sistem donarsa bir sonraki açılışta bu işaret görülür
    if (gk_apply(gpu, &s, mask) != 0) { Restore(gpu); MarkFailed(st, st["startupName"], "Açılış profili uygulanamadı"); st["startupEnabled"] = "0"; Save("status.ini", st); return 0; }
    int fails = 0;
    for (int t = 0; t < 90 && fails < 5; t += 3) { Sleep(3000); GkState cur; fails = gk_read(gpu, &cur, 0) == 0 ? 0 : fails + 1; }
    st = Load("status.ini");
    if (fails >= 5) { Restore(gpu); MarkFailed(st, st["startupName"], "Açılış profili sırasında GPU yanıt vermedi"); st["startupEnabled"] = "0"; }
    else st["bootPending"] = "0";
    Save("status.ini", st);
    return 0;
}

int main(int argc, char** argv) {
    char pd[MAX_PATH]; if (FAILED(SHGetFolderPathA(nullptr, CSIDL_COMMON_APPDATA, nullptr, 0, pd))) return 2;
    g_dir = string(pd) + "\\GpuKontrol"; CreateDirectoryA(g_dir.c_str(), nullptr);
    if (argc >= 3 && !strcmp(argv[1], "--guard")) return Guard(strtoul(argv[2], nullptr, 10));
    if (argc >= 2 && !strcmp(argv[1], "--boot")) return Boot();
    return 1;
}
