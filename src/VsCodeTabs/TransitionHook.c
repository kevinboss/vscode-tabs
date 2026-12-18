#include <windows.h>
#include <dwmapi.h>

// Windows loads this library into VS Code's main process and calls it on the thread that creates VS Code's windows.
// It runs in a process that is not ours, so it uses no C runtime, allocates nothing and touches only new windows.

#define SLOTS 8
#define REVEAL_AFTER_MS 1500

static HWND hidden[SLOTS];
static ULONGLONG hiddenSince[SLOTS];
static UINT revealMessage;
static HHOOK messageHook;
static UINT_PTR revealTimer;

static void Cloak(HWND hwnd, BOOL cloak)
{
    DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, &cloak, sizeof cloak);
}

static void RevealDue(HWND asked)
{
    ULONGLONG now = GetTickCount64();
    BOOL waiting = FALSE;
    int slot;

    for (slot = 0; slot < SLOTS; slot++)
    {
        if (hidden[slot] == NULL)
            continue;
        if (!IsWindow(hidden[slot]))
            hidden[slot] = NULL;
        else if (hidden[slot] == asked || now - hiddenSince[slot] >= REVEAL_AFTER_MS)
        {
            Cloak(hidden[slot], FALSE);
            hidden[slot] = NULL;
        }
        else
            waiting = TRUE;
    }
    if (!waiting && revealTimer != 0)
    {
        KillTimer(NULL, revealTimer);
        revealTimer = 0;
    }
}

static LRESULT CALLBACK OnGetMessage(int code, WPARAM wParam, LPARAM lParam)
{
    const MSG *message = (const MSG *)lParam;

    if (code >= 0 && wParam == PM_REMOVE && message->message == revealMessage)
        RevealDue(message->hwnd);
    return CallNextHookEx(NULL, code, wParam, lParam);
}

static void CALLBACK OnRevealTimer(HWND hwnd, UINT message, UINT_PTR id, DWORD time)
{
    (void)hwnd;
    (void)message;
    (void)id;
    (void)time;
    RevealDue(NULL);
}

// VS Code can take a while from creating a window to showing it, and the helper only starts placing it once it shows.
static void RestartWait(HWND hwnd)
{
    int slot;

    for (slot = 0; slot < SLOTS; slot++)
    {
        if (hidden[slot] == hwnd)
            hiddenSince[slot] = GetTickCount64();
    }
}

// The hook and the timer belong to VS Code's thread and outlive the helper, so the library must never unload while they exist.
static BOOL ArmRevealing(void)
{
    HMODULE self;

    if (messageHook != NULL)
        return TRUE;
    if (!GetModuleHandleExW(
            GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN, (LPCWSTR)&ArmRevealing, &self))
        return FALSE;
    revealMessage = RegisterWindowMessageW(L"VsCodeTabs.Reveal");
    if (revealMessage == 0)
        return FALSE;
    messageHook = SetWindowsHookExW(WH_GETMESSAGE, OnGetMessage, NULL, GetCurrentThreadId());
    return messageHook != NULL;
}

// Called while VS Code creates a window, before it can show it, and again when it shows it.
__declspec(dllexport) void CALLBACK OnWinEvent(
    HWINEVENTHOOK hook,
    DWORD event,
    HWND hwnd,
    LONG idObject,
    LONG idChild,
    DWORD thread,
    DWORD time)
{
    WCHAR name[32];
    BOOL disabled = TRUE;
    int slot;

    (void)hook;
    (void)thread;
    (void)time;
    if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF || hwnd == NULL)
        return;
    if (event == EVENT_OBJECT_SHOW)
    {
        RestartWait(hwnd);
        return;
    }
    if (event != EVENT_OBJECT_CREATE)
        return;
    // The same windows that Win.IsVsCodeFrame accepts, so the helper releases every window this holds.
    if (GetClassNameW(hwnd, name, ARRAYSIZE(name)) == 0 || lstrcmpW(name, L"Chrome_WidgetWin_1") != 0)
        return;
    if (GetWindow(hwnd, GW_OWNER) != NULL || (GetWindowLongPtrW(hwnd, GWL_STYLE) & WS_THICKFRAME) == 0)
        return;
    DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, &disabled, sizeof disabled);

    // VS Code shows a new window at its own default size first, so it stays cloaked until the helper has placed it.
    if (!ArmRevealing())
        return;
    for (slot = 0; slot < SLOTS; slot++)
    {
        if (hidden[slot] != NULL)
            continue;
        if (revealTimer == 0)
            revealTimer = SetTimer(NULL, 0, REVEAL_AFTER_MS / 3, OnRevealTimer);
        if (revealTimer == 0)
            return;
        hidden[slot] = hwnd;
        hiddenSince[slot] = GetTickCount64();
        Cloak(hwnd, TRUE);
        return;
    }
}
