/* Undercroft Receiver launcher, licensed under the repository MIT License.
 * Uses only the installed Windows system libraries and Microsoft .NET host.
 */
#include <windows.h>
#include <shlobj.h>
#include <shellapi.h>
#include <intrin.h>

/* Runtime-free fail-fast hook for the compiler's array range checks. */
__declspec(noreturn) void __cdecl __report_rangecheckfailure(void) {
    __fastfail(FAST_FAIL_RANGE_CHECK_FAILURE);
}

enum { MaxCommand = 32767 };
static WCHAR folder[MaxCommand], command[MaxCommand];
static WCHAR host[MAX_PATH], install[MAX_PATH];
static STARTUPINFOW startup;
static PROCESS_INFORMATION process;

static BOOL append(WCHAR* out, DWORD cap, DWORD* at, const WCHAR* in) {
    while (*in) {
        if (*at >= cap - 1) return FALSE;
        out[(*at)++] = *in++;
    }
    out[*at] = L'\0';
    return TRUE;
}

static void fail(LPCWSTR detail, BOOL smoke) {
    if (!smoke) MessageBoxW(NULL, detail, L"Undercroft Receiver", MB_OK | MB_ICONERROR);
    ExitProcess(1);
}

void WINAPI ReceiverEntry(void) {
    static const WCHAR runtimeHelp[] =
        L"Install the Microsoft .NET 10 Desktop Runtime (Windows x64), then reopen Undercroft Receiver.";
    int argc = 0;
    LPWSTR* argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    BOOL smoke = argv && argc == 2 && lstrcmpW(argv[1], L"--smoke-ui") == 0;
    if (argv) LocalFree(argv);

    DWORD n = GetModuleFileNameW(NULL, folder, MaxCommand);
    if (n == 0 || n >= MaxCommand) fail(L"Cannot find the application folder.", smoke);
    while (n > 0 && folder[n - 1] != L'\\') --n;
    if (!n) fail(L"Cannot find the application folder.", smoke);
    folder[n] = L'\0';

    DWORD at = 0;
    if (FAILED(SHGetFolderPathW(NULL, CSIDL_PROGRAM_FILES, NULL, SHGFP_TYPE_CURRENT, install)) ||
        !append(host, MAX_PATH, &at, install) ||
        !append(host, MAX_PATH, &at, L"\\dotnet\\dotnet.exe") ||
        GetFileAttributesW(host) == INVALID_FILE_ATTRIBUTES)
        fail(runtimeHelp, smoke);

    at = 0;
    if (!append(command, MaxCommand, &at, L"\"") ||
        !append(command, MaxCommand, &at, host) ||
        !append(command, MaxCommand, &at, L"\" \"") ||
        !append(command, MaxCommand, &at, folder) ||
        !append(command, MaxCommand, &at, L"Undercroft Receiver.dll\"") ||
        (smoke && !append(command, MaxCommand, &at, L" --smoke-ui")))
        fail(L"The application path is too long. Extract the full ZIP to a shorter path.", smoke);

    startup.cb = sizeof(startup);
    if (!CreateProcessW(host, command, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, folder, &startup, &process))
        fail(runtimeHelp, smoke);

    DWORD code = 1;
    CloseHandle(process.hThread);
    if (WaitForSingleObject(process.hProcess, INFINITE) == WAIT_OBJECT_0)
        GetExitCodeProcess(process.hProcess, &code);
    CloseHandle(process.hProcess);
    if (code != 0 && !smoke)
        fail(L"Undercroft Receiver stopped or could not start. Keep the extracted files together and check that the Microsoft .NET 10 Desktop Runtime (x64) is installed.", FALSE);
    ExitProcess(code);
}
