/* xinput1_4.dll beside xenia_canary_netplay.exe: the Game Launcher's controller remap.
   The emulator's XInput reader loads xinput1_4.dll from its own folder first (xenia src/xenia/hid/xinput/xinput_input_driver.cc,
   LoadLibraryW). Every call goes on to Windows' own xinput1_4.dll; the button reads are rewritten from
   %LOCALAPPDATA%\PSUPrivateServer\controller.ini ("button = what it does", none = nothing). No file = no change. */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <xinput.h>
#include <wchar.h>

typedef DWORD (WINAPI *GetStateFn)(DWORD, XINPUT_STATE *);
typedef DWORD (WINAPI *KeystrokeFn)(DWORD, DWORD, PXINPUT_KEYSTROKE);
typedef DWORD (WINAPI *AnyFn)(UINT_PTR, UINT_PTR, UINT_PTR, UINT_PTR);
typedef void (WINAPI *EnableFn)(BOOL);

static HMODULE real;
static FARPROC fGetState, fGetStateEx, fSetState, fCaps, fEnable, fBattery, fKeystroke, fAudio, f101, f102, f103, f104, f108;

#define N 16
static const char *names[N] = { "a", "b", "x", "y", "lb", "rb", "lt", "rt", "back", "start", "ls", "rs", "up", "down", "left", "right" };
static const WORD bits[N] = { XINPUT_GAMEPAD_A, XINPUT_GAMEPAD_B, XINPUT_GAMEPAD_X, XINPUT_GAMEPAD_Y, XINPUT_GAMEPAD_LEFT_SHOULDER,
    XINPUT_GAMEPAD_RIGHT_SHOULDER, 0, 0, XINPUT_GAMEPAD_BACK, XINPUT_GAMEPAD_START, XINPUT_GAMEPAD_LEFT_THUMB, XINPUT_GAMEPAD_RIGHT_THUMB,
    XINPUT_GAMEPAD_DPAD_UP, XINPUT_GAMEPAD_DPAD_DOWN, XINPUT_GAMEPAD_DPAD_LEFT, XINPUT_GAMEPAD_DPAD_RIGHT };
static const WORD keys[N] = { VK_PAD_A, VK_PAD_B, VK_PAD_X, VK_PAD_Y, VK_PAD_LSHOULDER, VK_PAD_RSHOULDER, VK_PAD_LTRIGGER, VK_PAD_RTRIGGER,
    VK_PAD_BACK, VK_PAD_START, VK_PAD_LTHUMB_PRESS, VK_PAD_RTHUMB_PRESS, VK_PAD_DPAD_UP, VK_PAD_DPAD_DOWN, VK_PAD_DPAD_LEFT, VK_PAD_DPAD_RIGHT };
#define LT 6
#define RT 7
#define NONE -1

static int map[N];          /* map[source] = target index, or NONE */
static int active;          /* a controller.ini is in use */
static FILETIME seen;
static ULONGLONG checked;

static void Identity(void) { for (int i = 0; i < N; i++) map[i] = i; active = 0; }

static int Find(const char *s, int len)
{
    for (int i = 0; i < N; i++) if ((int)strlen(names[i]) == len && _strnicmp(names[i], s, len) == 0) return i;
    return -2;
}

static void Load(void)
{
    WCHAR path[MAX_PATH];
    DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", path, MAX_PATH);
    if (n == 0 || n > MAX_PATH - 48) { Identity(); return; }
    wcscat_s(path, MAX_PATH, L"\\PSUPrivateServer\\controller.ini");
    WIN32_FILE_ATTRIBUTE_DATA a;
    if (!GetFileAttributesExW(path, GetFileExInfoStandard, &a)) { Identity(); seen.dwLowDateTime = seen.dwHighDateTime = 0; return; }
    if (CompareFileTime(&a.ftLastWriteTime, &seen) == 0 && active) return;
    seen = a.ftLastWriteTime;
    HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    if (h == INVALID_HANDLE_VALUE) { Identity(); return; }
    char buf[4096];
    DWORD got = 0;
    ReadFile(h, buf, sizeof(buf) - 1, &got, NULL);
    CloseHandle(h);
    buf[got] = 0;
    Identity();
    active = 1;
    for (char *line = buf; *line; )
    {
        char *end = line;
        while (*end && *end != '\n') end++;
        char *eq = line;
        while (eq < end && *eq != '=') eq++;
        if (*line != '#' && eq < end)
        {
            char *k = line, *ke = eq, *v = eq + 1, *ve = end;
            while (k < ke && (*k == ' ' || *k == '\t')) k++;
            while (ke > k && (ke[-1] == ' ' || ke[-1] == '\t')) ke--;
            while (v < ve && (*v == ' ' || *v == '\t')) v++;
            while (ve > v && (ve[-1] == ' ' || ve[-1] == '\t' || ve[-1] == '\r')) ve--;
            int src = Find(k, (int)(ke - k));
            int dst = (ve - v == 4 && _strnicmp(v, "none", 4) == 0) ? NONE : Find(v, (int)(ve - v));
            if (src >= 0 && dst != -2) map[src] = dst;
        }
        line = *end ? end + 1 : end;
    }
}

static void Refresh(void)
{
    ULONGLONG now = GetTickCount64();
    if (checked == 0 || now - checked > 1000) { checked = now; Load(); }
}

static void Remap(XINPUT_GAMEPAD *g)
{
    if (!active) return;
    WORD in = g->wButtons, out = in & 0x0400;          /* the guide button (XInputGetStateEx) stays */
    BYTE lt = 0, rt = 0;
    for (int s = 0; s < N; s++)
    {
        int t = map[s];
        if (t == NONE) continue;
        int trig = s == LT || s == RT;
        BYTE analog = s == LT ? g->bLeftTrigger : s == RT ? g->bRightTrigger : 0;
        int pressed = trig ? analog > XINPUT_GAMEPAD_TRIGGER_THRESHOLD : (in & bits[s]) != 0;
        if (t == LT || t == RT)
        {
            BYTE v = trig ? analog : (BYTE)(pressed ? 255 : 0);
            if (t == LT && v > lt) lt = v;
            if (t == RT && v > rt) rt = v;
        }
        else if (pressed) out |= bits[t];
    }
    g->wButtons = out;
    g->bLeftTrigger = lt;
    g->bRightTrigger = rt;
}

static void Real(void)
{
    if (real) return;
    WCHAR path[MAX_PATH];
    UINT n = GetSystemDirectoryW(path, MAX_PATH);
    if (n == 0 || n > MAX_PATH - 20) return;
    wcscat_s(path, MAX_PATH, L"\\xinput1_4.dll");
    real = LoadLibraryW(path);
    if (!real) return;
    fGetState = GetProcAddress(real, "XInputGetState");
    fGetStateEx = GetProcAddress(real, (LPCSTR)100);
    fSetState = GetProcAddress(real, "XInputSetState");
    fCaps = GetProcAddress(real, "XInputGetCapabilities");
    fEnable = GetProcAddress(real, "XInputEnable");
    fBattery = GetProcAddress(real, "XInputGetBatteryInformation");
    fKeystroke = GetProcAddress(real, "XInputGetKeystroke");
    fAudio = GetProcAddress(real, "XInputGetAudioDeviceIds");
    f101 = GetProcAddress(real, (LPCSTR)101);
    f102 = GetProcAddress(real, (LPCSTR)102);
    f103 = GetProcAddress(real, (LPCSTR)103);
    f104 = GetProcAddress(real, (LPCSTR)104);
    f108 = GetProcAddress(real, (LPCSTR)108);
}

#define FORWARD(fp, a, b, c, d) (Real(), (fp) ? ((AnyFn)(fp))((UINT_PTR)(a), (UINT_PTR)(b), (UINT_PTR)(c), (UINT_PTR)(d)) : ERROR_DEVICE_NOT_CONNECTED)

DWORD WINAPI Proxy_XInputGetState(DWORD user, XINPUT_STATE *state)
{
    Real();
    if (!fGetState) return ERROR_DEVICE_NOT_CONNECTED;
    DWORD r = ((GetStateFn)fGetState)(user, state);
    if (r == ERROR_SUCCESS && state) { Refresh(); Remap(&state->Gamepad); }
    return r;
}

DWORD WINAPI Proxy_XInputGetStateEx(DWORD user, XINPUT_STATE *state)
{
    Real();
    if (!fGetStateEx) return Proxy_XInputGetState(user, state);
    DWORD r = ((GetStateFn)fGetStateEx)(user, state);
    if (r == ERROR_SUCCESS && state) { Refresh(); Remap(&state->Gamepad); }
    return r;
}

DWORD WINAPI Proxy_XInputGetKeystroke(DWORD user, DWORD reserved, PXINPUT_KEYSTROKE k)
{
    Real();
    if (!fKeystroke) return ERROR_DEVICE_NOT_CONNECTED;
    for (int tries = 0; tries < 32; tries++)
    {
        DWORD r = ((KeystrokeFn)fKeystroke)(user, reserved, k);
        if (r != ERROR_SUCCESS || !k) return r;
        Refresh();
        if (!active) return r;
        int s = -1;
        for (int i = 0; i < N; i++) if (keys[i] == k->VirtualKey) s = i;
        if (s < 0) return r;                          /* the sticks' keystrokes stay */
        if (map[s] == NONE) continue;                 /* a blanked button sends nothing */
        k->VirtualKey = keys[map[s]];
        return r;
    }
    return ERROR_EMPTY;
}

DWORD WINAPI Proxy_XInputSetState(DWORD user, XINPUT_VIBRATION *v) { return FORWARD(fSetState, user, v, 0, 0); }
DWORD WINAPI Proxy_XInputGetCapabilities(DWORD user, DWORD flags, XINPUT_CAPABILITIES *c) { return FORWARD(fCaps, user, flags, c, 0); }
void WINAPI Proxy_XInputEnable(BOOL enable) { Real(); if (fEnable) ((EnableFn)fEnable)(enable); }
DWORD WINAPI Proxy_XInputGetBatteryInformation(DWORD user, BYTE type, XINPUT_BATTERY_INFORMATION *b) { return FORWARD(fBattery, user, type, b, 0); }
DWORD WINAPI Proxy_XInputGetAudioDeviceIds(DWORD user, LPWSTR r, UINT *rc, LPWSTR c, UINT *cc)
{
    Real();
    if (!fAudio) return ERROR_DEVICE_NOT_CONNECTED;
    return ((DWORD (WINAPI *)(DWORD, LPWSTR, UINT *, LPWSTR, UINT *))fAudio)(user, r, rc, c, cc);
}
DWORD WINAPI Proxy_Ord101(UINT_PTR a, UINT_PTR b, UINT_PTR c, UINT_PTR d) { return FORWARD(f101, a, b, c, d); }
DWORD WINAPI Proxy_Ord102(UINT_PTR a, UINT_PTR b, UINT_PTR c, UINT_PTR d) { return FORWARD(f102, a, b, c, d); }
DWORD WINAPI Proxy_Ord103(UINT_PTR a, UINT_PTR b, UINT_PTR c, UINT_PTR d) { return FORWARD(f103, a, b, c, d); }
DWORD WINAPI Proxy_Ord104(UINT_PTR a, UINT_PTR b, UINT_PTR c, UINT_PTR d) { return FORWARD(f104, a, b, c, d); }
DWORD WINAPI Proxy_Ord108(UINT_PTR a, UINT_PTR b, UINT_PTR c, UINT_PTR d) { return FORWARD(f108, a, b, c, d); }

BOOL WINAPI DllMain(HINSTANCE h, DWORD why, LPVOID r)
{
    if (why == DLL_PROCESS_ATTACH) { DisableThreadLibraryCalls(h); Identity(); }
    return TRUE;
}
