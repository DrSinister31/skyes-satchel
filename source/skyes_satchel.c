// Copyright (c) 2026 Aporia Nous. See LICENSE.
// skyes_satchel.dll - gives one item when Skye's Satchel asks for it.
//
// A mod loader loads this DLL into an offline, modded ELDEN RING 1.04. It watches
// SkyesSatchel\request.txt next to itself and calls the game's own "give item"
// function. It hooks nothing, changes no game code or files, and never uses the network.
//
// Request : "<8 hex digits item id>,<quantity 1-999>,<nonce: 1-32 digits>"
// Response: "<nonce>,OK"  or  "<nonce>,ERR:<reason>"
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdint.h>

#define POLL_MS 200
#define ANY (-1)

// Facts about 1.04 come from two public tools that gave items on that version in April 2022:
//   [T] The Grand Archives 1.04 item list v0.5.0      [P] veeenu's eldenring-practice-tool
// The request layout and the call are the same in both.
typedef struct { uint32_t count, id, quantity, durability; int32_t ash_of_war; } GiveRequest;
typedef void (*GiveItem)(void *map_item_man, GiveRequest *request, void *scratch, int zero);

// [P] Addresses relative to eldenring.exe. Used only when the bytes found there match.
static const struct { DWORD version_low; uint32_t give, item_man, world; } KNOWN[] = {
    { MAKELONG(0, 0), 0x552330, 0x3C09B50, 0x3C080E8 },     // 1.04    = 1.4.0
    { MAKELONG(0, 1), 0x552240, 0x3C09B50, 0x3C080E8 },     // 1.04.1  = 1.4.1
};
// [P] First bytes of the give function in 1.04.
static const short GIVE_START[] = { 0x40, 0x55, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55, 0x41, 0x56, 0x41, 0x57, 0x48, 0x8D, 0xAC, 0x24,
                                    0x70, 0xFF, 0xFF, 0xFF, 0x48, 0x81, 0xEC, 0x90, 0x01, 0x00, 0x00, 0x48, 0xC7, 0x45, 0xC8, 0xFE,
                                    0xFF, 0xFF, 0xFF, 0x48, 0x89, 0x9C, 0x24, 0xD8 };
// [T] Bytes 0x52 into the same function.
static const short GIVE_INSIDE[] = { 0x8B, 0x02, 0x83, 0xF8, 0x0A };
#define GIVE_INSIDE_AT 0x52
// [T][P] Code that loads the item manager and world character manager: mov reg,[rip+disp32] ...
static const short ITEM_MAN[] = { 0x48, 0x8B, 0x0D, ANY, ANY, ANY, ANY, 0xC7, 0x44, 0x24, 0x50, 0xFF, 0xFF, 0xFF, 0xFF,
                                  0xC7, 0x45, 0xA0, 0xFF, 0xFF, 0xFF, 0xFF, 0x48, 0x85, 0xC9, 0x75, 0x2E };
static const short WORLD[] = { 0x48, 0x8B, 0x05, ANY, ANY, ANY, ANY, 0x48, 0x85, 0xC0, 0x74, 0x0F, 0x48, 0x39, 0x88, ANY, ANY, ANY, ANY,
                               0x75, 0x06, 0x89, 0xB1, 0x5C, 0x03, 0x00, 0x00, 0x0F, 0x28, 0x05, ANY, ANY, ANY, ANY, 0x4C, 0x8D, 0x45, 0xE7 };
#define LENGTH(a) (sizeof(a) / sizeof *(a))
#define PLAYER 0x18468              // [P] player pointer inside the world character manager, 1.02 to 1.06

static wchar_t request_path[MAX_PATH + 64], response_path[MAX_PATH + 64], temp_path[MAX_PATH + 64], log_path[MAX_PATH + 64];
static GiveItem give_item;
static void **item_man, **world;    // addresses of the game's global pointers
static DWORD version_low;           // patch and build number of the running game

static BOOL write_file(const wchar_t *path, const char *text, DWORD how)
{
    HANDLE f = CreateFileW(path, how == OPEN_ALWAYS ? FILE_APPEND_DATA : GENERIC_WRITE, FILE_SHARE_READ, NULL, how, FILE_ATTRIBUTE_NORMAL, NULL);
    DWORD n;
    BOOL ok;
    if (f == INVALID_HANDLE_VALUE) return FALSE;
    ok = WriteFile(f, text, (DWORD)strlen(text), &n, NULL);
    CloseHandle(f);
    return ok;
}

static void log_line(const char *format, ...)
{
    char text[400];
    SYSTEMTIME t;
    va_list args;
    int n;
    GetLocalTime(&t);
    n = snprintf(text, sizeof text, "%02d:%02d:%02d  ", t.wHour, t.wMinute, t.wSecond);
    va_start(args, format);
    vsnprintf(text + n, sizeof text - n - 2, format, args);
    va_end(args);
    strcat(text, "\r\n");
    write_file(log_path, text, OPEN_ALWAYS);
}

// Finds a pattern in the game's executable sections. Returns NULL unless it occurs exactly once.
static uint8_t *find_once(uint8_t *base, const short *pattern, size_t length, const char *name)
{
    IMAGE_NT_HEADERS *nt = (IMAGE_NT_HEADERS *)(base + ((IMAGE_DOS_HEADER *)base)->e_lfanew);
    IMAGE_SECTION_HEADER *section = IMAGE_FIRST_SECTION(nt);
    uint8_t *found = NULL;
    int hits = 0;
    for (int s = 0; s < nt->FileHeader.NumberOfSections; s++, section++) {
        uint8_t *p = base + section->VirtualAddress, *end = p + section->Misc.VirtualSize;
        if (!(section->Characteristics & IMAGE_SCN_MEM_EXECUTE)) continue;
        while (p + length <= end) {
            MEMORY_BASIC_INFORMATION m;
            uint8_t *stop;
            if (!VirtualQuery(p, &m, sizeof m)) break;
            stop = (uint8_t *)m.BaseAddress + m.RegionSize;
            if (m.State != MEM_COMMIT || (m.Protect & (PAGE_NOACCESS | PAGE_GUARD))) { p = stop; continue; }
            if (stop > end) stop = end;
            for (; p + length <= stop; p++) {
                size_t i = 0;
                while (i < length && (pattern[i] == ANY || p[i] == pattern[i])) i++;
                if (i == length) { found = p; hits++; }
            }
            p = stop;
        }
    }
    log_line("%s: found %d time(s)%s", name, hits, hits == 1 ? "" : ", so not used");
    return hits == 1 ? found : NULL;
}

static BOOL readable(const void *p, size_t size)
{
    MEMORY_BASIC_INFORMATION m;
    if (!VirtualQuery(p, &m, sizeof m)) return FALSE;
    return m.State == MEM_COMMIT && !(m.Protect & (PAGE_NOACCESS | PAGE_GUARD))
        && (uint8_t *)p + size <= (uint8_t *)m.BaseAddress + m.RegionSize;
}

// Game version 1.04.x is numbered 1.4.x in eldenring.exe.
static BOOL is_version_104(void)
{
    HRSRC r = FindResourceW(NULL, MAKEINTRESOURCEW(1), (LPCWSTR)RT_VERSION);
    HGLOBAL h = r ? LoadResource(NULL, r) : NULL;
    const uint8_t *p = h ? LockResource(h) : NULL;
    DWORD size = r ? SizeofResource(NULL, r) : 0;
    for (DWORD i = 0; p && i + sizeof(VS_FIXEDFILEINFO) <= size; i += 4) {
        const VS_FIXEDFILEINFO *v = (const VS_FIXEDFILEINFO *)(p + i);
        if (v->dwSignature != 0xFEEF04BD) continue;
        log_line("game version %u.%u.%u.%u", HIWORD(v->dwProductVersionMS), LOWORD(v->dwProductVersionMS), HIWORD(v->dwProductVersionLS), LOWORD(v->dwProductVersionLS));
        version_low = v->dwProductVersionLS;
        return v->dwProductVersionMS == MAKELONG(4, 1);
    }
    log_line("game version not found");
    return FALSE;
}

static BOOL matches(const uint8_t *p, const short *pattern, size_t length)
{
    if (!readable(p, length)) return FALSE;
    for (size_t i = 0; i < length; i++) if (pattern[i] != ANY && p[i] != pattern[i]) return FALSE;
    return TRUE;
}

// A global pointer: read its address out of the code that uses it, or use the known address.
static void **find_global(uint8_t *base, const short *pattern, size_t length, uint32_t known, const char *name)
{
    uint8_t *code = find_once(base, pattern, length, name);
    uint8_t *p = code ? code + 7 + *(int32_t *)(code + 3) : known ? base + known : NULL;
    if (!p || ((uintptr_t)p & 7) || !readable(p, sizeof(void *))) { log_line("%s: no usable address", name); return NULL; }
    log_line("%s: at +%X%s", name, (unsigned)(p - base), !known ? "" : p == base + known ? ", as expected" : ", differs from the known address");
    return (void **)p;
}

static BOOL resolve(void)
{
    uint8_t *base = (uint8_t *)GetModuleHandleW(NULL), *give = NULL, *inside;
    uint32_t known_man = 0, known_world = 0;
    if (give_item) return TRUE;
    if (!is_version_104()) { log_line("this DLL only supports 1.04 (1.4.x)"); return FALSE; }
    for (size_t i = 0; i < LENGTH(KNOWN); i++) {
        // The low word is the build number, which the known addresses do not depend on.
        if (HIWORD(KNOWN[i].version_low) != HIWORD(version_low) || !matches(base + KNOWN[i].give, GIVE_START, LENGTH(GIVE_START))) continue;
        give = base + KNOWN[i].give;
        known_man = KNOWN[i].item_man;
        known_world = KNOWN[i].world;
        log_line("give function: at the known address");
    }
    if (!give) give = find_once(base, GIVE_START, LENGTH(GIVE_START), "give function start");
    if (!give && (inside = find_once(base, GIVE_INSIDE, LENGTH(GIVE_INSIDE), "give function inside"))) give = inside - GIVE_INSIDE_AT;
    if (!give) return FALSE;
    log_line("give function: +%X, inner bytes %s", (unsigned)(give - base), matches(give + GIVE_INSIDE_AT, GIVE_INSIDE, LENGTH(GIVE_INSIDE)) ? "match" : "differ");
    item_man = find_global(base, ITEM_MAN, LENGTH(ITEM_MAN), known_man, "item manager");
    world = find_global(base, WORLD, LENGTH(WORLD), known_world, "world");
    if (!item_man || !world) return FALSE;
    give_item = (GiveItem)give;
    return TRUE;
}

// The item manager can exist at the title screen, so check for the player's character itself.
static BOOL character_loaded(void)
{
    uint8_t *w = *world;
    void **player = (void **)(w + PLAYER);
    return w && readable(player, sizeof *player) && *player && readable(*player, sizeof(void *));
}

// Returns NULL on success or the reason it was refused.
static const char *give(uint32_t id, uint32_t quantity)
{
    static uint8_t scratch[0x1000] __attribute__((aligned(16)));
    static struct { GiveRequest r; uint8_t padding[256]; } request __attribute__((aligned(16)));
    void *man;
    if (!resolve()) return "this game build is not a supported 1.04 (see log.txt)";
    man = *item_man;
    if (!man || !readable(man, sizeof(void *)) || !character_loaded()) return "load a character first";
    memset(scratch, 0, sizeof scratch);
    memset(&request, 0, sizeof request);
    request.r.count = 1;
    request.r.id = id;
    request.r.quantity = quantity;
    request.r.ash_of_war = -1;
    log_line("giving %08X x%u", id, quantity);
    give_item(man, &request.r, scratch, 0);
    log_line("done");
    return NULL;
}

static BOOL digits(const char *s, size_t min, size_t max)
{
    size_t n = strspn(s, "0123456789");
    return n >= min && n <= max && s[n] == 0;
}

// Strict: anything that is not exactly the format above is rejected.
static BOOL parse(char *text, uint32_t *id, uint32_t *quantity, char **nonce)
{
    char *q = strchr(text, ','), *n = q ? strchr(q + 1, ',') : NULL;
    uint32_t kind;
    if (!n) return FALSE;
    *q++ = 0;
    *n++ = 0;
    n[strcspn(n, "\r\n")] = 0;
    if (strlen(text) != 8 || strspn(text, "0123456789ABCDEFabcdef") != 8 || !digits(q, 1, 3) || !digits(n, 1, 32)) return FALSE;
    *id = strtoul(text, NULL, 16);
    *quantity = strtoul(q, NULL, 10);
    *nonce = n;
    kind = *id >> 28;               // 0 weapon, 1 armor, 2 talisman, 4 goods, 8 ash of war
    return *quantity >= 1 && (kind <= 2 || kind == 4 || kind == 8) && (*id & 0x0FFFFFFF);
}

static void handle_request(void)
{
    char text[128], reply[256], *nonce;
    uint32_t id, quantity;
    const char *error;
    DWORD n = 0;
    // No sharing: fails while the app is still writing, and we try again on the next poll.
    HANDLE f = CreateFileW(request_path, GENERIC_READ, 0, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) return;
    if (!ReadFile(f, text, sizeof text - 1, &n, NULL)) n = 0;
    CloseHandle(f);
    text[n] = 0;
    // If the request cannot be removed, do not act on it, or it would repeat forever.
    if (!DeleteFileW(request_path)) return;
    if (!parse(text, &id, &quantity, &nonce)) { log_line("ignored a malformed request"); return; }
    error = give(id, quantity);
    snprintf(reply, sizeof reply, error ? "%s,ERR:%s" : "%s,OK", nonce, error);
    for (int i = 0; i < 10; i++, Sleep(50))     // write then rename, so the app never sees half a reply
        if (write_file(temp_path, reply, CREATE_ALWAYS) && MoveFileExW(temp_path, response_path, MOVEFILE_REPLACE_EXISTING)) return;
    log_line("could not write the reply");
}

static DWORD WINAPI worker(void *module)
{
    wchar_t dir[MAX_PATH], *slash;
    DWORD n = GetModuleFileNameW((HMODULE)module, dir, MAX_PATH);
    if (!n || n >= MAX_PATH || !(slash = wcsrchr(dir, L'\\'))) return 0;
    *slash = 0;
    _snwprintf(request_path, MAX_PATH + 64, L"%ls\\SkyesSatchel", dir);
    CreateDirectoryW(request_path, NULL);
    _snwprintf(response_path, MAX_PATH + 64, L"%ls\\SkyesSatchel\\response.txt", dir);
    _snwprintf(temp_path, MAX_PATH + 64, L"%ls\\SkyesSatchel\\response.tmp", dir);
    _snwprintf(log_path, MAX_PATH + 64, L"%ls\\SkyesSatchel\\log.txt", dir);
    _snwprintf(request_path, MAX_PATH + 64, L"%ls\\SkyesSatchel\\request.txt", dir);
    DeleteFileW(log_path);
    DeleteFileW(request_path);      // left over from an earlier session
    log_line("loaded");
    for (;;) {
        Sleep(POLL_MS);
        handle_request();
    }
}

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, void *reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        HANDLE t;
        DisableThreadLibraryCalls(module);
        t = CreateThread(NULL, 0, worker, module, 0, NULL);
        if (t) CloseHandle(t);
    }
    return TRUE;
}
