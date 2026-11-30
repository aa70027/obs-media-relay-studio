/* Native entry point: diagnostics must work even when the CLR cannot start. */
#ifndef UNICODE
#define UNICODE 1
#endif
#ifndef _UNICODE
#define _UNICODE 1
#endif
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <bcrypt.h>
#include <commctrl.h>
#include "SetupPayload.h"

/* Keep the entry point independent of both .NET and the C runtime. */
void *memset(void *target, int value, size_t count) {
    volatile unsigned char *output = target;
    while (count--) *output++ = (unsigned char)value;
    return target;
}

void *memcpy(void *target, const void *source, size_t count) {
    volatile unsigned char *output = target;
    const unsigned char *input = source;
    while (count--) *output++ = *input++;
    return target;
}

#define _snwprintf wnsprintfW
#define wcslen lstrlenW
#define wcscmp lstrcmpW

static WCHAR log_path[4096];
static BOOL quiet;
static BOOL log_ready;
static int language;
static const WCHAR *local_text(const WCHAR *fa, const WCHAR *en, const WCHAR *ar) {
    return language == 1 ? en : language == 2 ? ar : fa;
}

static BOOL choose_language(HINSTANCE instance) {
    HMODULE controls = LoadLibraryW(L"comctl32.dll");
    typedef HRESULT (WINAPI *TaskDialogFn)(const TASKDIALOGCONFIG *, int *, int *, BOOL *);
    TaskDialogFn dialog = controls ? (TaskDialogFn)GetProcAddress(controls, "TaskDialogIndirect") : NULL;
    if (!dialog) { if (controls) FreeLibrary(controls); return TRUE; } /* Managed fallback also asks. */
    TASKDIALOG_BUTTON buttons[3] = {{100, L"فارسی"}, {101, L"English"}, {102, L"العربية"}};
    TASKDIALOGCONFIG config = {0};
    config.cbSize = sizeof config; config.hInstance = instance;
    config.pszWindowTitle = L"ZRMM Studio Setup";
    config.pszMainInstruction = L"انتخاب زبان · Select language · اختر اللغة";
    config.pszContent = L"Amir Rahimi\nhttps://github.com/aa70027";
    config.dwFlags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_USE_HICON_MAIN;
    config.hMainIcon = LoadIconW(instance, MAKEINTRESOURCEW(1));
    config.cButtons = 3; config.pButtons = buttons; config.nDefaultButton = 100;
    int selected = 0;
    HRESULT result = dialog(&config, &selected, NULL, NULL);
    FreeLibrary(controls);
    if (FAILED(result)) return TRUE;
    if (selected < 100 || selected > 102) return FALSE;
    language = selected - 100;
    SetEnvironmentVariableW(L"ZRMM_SETUP_LANGUAGE", language == 1 ? L"en" : language == 2 ? L"ar" : L"fa");
    return TRUE;
}

static void trace(const WCHAR *message) {
    SYSTEMTIME time;
    static WCHAR line[6144];
    static char utf8[24576];
    DWORD written;
    GetLocalTime(&time);
    _snwprintf(line, 6143, L"%04u-%02u-%02uT%02u:%02u:%02u NATIVE %ls\r\n",
        time.wYear, time.wMonth, time.wDay, time.wHour, time.wMinute, time.wSecond, message);
    line[6143] = 0;
    int length = WideCharToMultiByte(CP_UTF8, 0, line, -1, utf8, sizeof utf8, NULL, NULL);
    HANDLE file = CreateFileW(log_path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
        NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file != INVALID_HANDLE_VALUE) {
        if (length > 1 && WriteFile(file, utf8, (DWORD)length - 1, &written, NULL)) log_ready = TRUE;
        CloseHandle(file);
    }
}

static void init_log(void) {
    static WCHAR folder[4096];
    DWORD length = GetTempPathW(4096, folder);
    if (length && length < 4000) {
        _snwprintf(log_path, 4095, L"%lsZRMM-Studio-Setup.log", folder);
        trace(L"BOOTSTRAP " WIDEN_VERSION L" started before .NET");
    }
    if (!log_ready && SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, folder))) {
        _snwprintf(log_path, 4095, L"%ls\\ZRMM-Studio-Setup.log", folder);
        trace(L"BOOTSTRAP " WIDEN_VERSION L" started; TEMP log unavailable");
    }
}

static int fail(const WCHAR *reason, DWORD code) {
    static WCHAR system[1024], message[6144];
    system[0] = 0;
    if (code) FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
        NULL, code, 0, system, 1024, NULL);
    _snwprintf(message, 6143, L"%ls\n\nWindows code: %lu (0x%08lX)\n%ls\n\nگزارش / Log:\n%ls",
        reason, code, code, system, log_ready ? log_path : L"Cannot write to TEMP or LocalAppData");
    message[6143] = 0;
    trace(message);
    if (code == ERROR_CRC) trace(L"Installer integrity check failed; download again.");
    if (!quiet) MessageBoxW(NULL, message, L"ZRMM Studio Setup", MB_OK | MB_ICONERROR);
    return code ? (int)code : 1;
}

static BOOL write_new(const WCHAR *path, const void *data, DWORD length) {
    HANDLE file = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE) return FALSE;
    DWORD written = 0;
    BOOL ok = WriteFile(file, data, length, &written, NULL) && written == length && FlushFileBuffers(file);
    DWORD error = GetLastError();
    CloseHandle(file);
    if (!ok) SetLastError(error ? error : ERROR_WRITE_FAULT);
    return ok;
}

static BOOL valid_payload(const unsigned char *data, DWORD size) {
    BCRYPT_ALG_HANDLE algorithm = NULL;
    BCRYPT_HASH_HANDLE hash = NULL;
    unsigned char digest[32];
    BOOL ok = BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, NULL, 0) >= 0;
    if (ok) ok = BCryptCreateHash(algorithm, &hash, NULL, 0, NULL, 0, 0) >= 0;
    if (ok) ok = BCryptHashData(hash, (PUCHAR)data, size, 0) >= 0;
    if (ok) ok = BCryptFinishHash(hash, digest, sizeof digest, 0) >= 0;
    if (ok) {
        for (unsigned int i = 0; i < sizeof digest; i++) if (digest[i] != payload_sha256[i]) { ok = FALSE; break; }
    }
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    return ok;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR tail, int show) {
    (void)previous; (void)show;
    int count;
    LPWSTR *args = CommandLineToArgvW(GetCommandLineW(), &count);
    BOOL diagnose = FALSE, selected_language = FALSE;
    for (int i = 1; args && i < count; i++) {
        if (!wcscmp(args[i], L"--quiet") || !wcscmp(args[i], L"--silent") || !wcscmp(args[i], L"--update")) quiet = TRUE;
        if (!wcscmp(args[i], L"--diagnose")) diagnose = TRUE;
        if (!wcscmp(args[i], L"--language=en")) { language = 1; selected_language = TRUE; }
        if (!wcscmp(args[i], L"--language=ar")) { language = 2; selected_language = TRUE; }
        if (!wcscmp(args[i], L"--language=fa")) { language = 0; selected_language = TRUE; }
    }
    if (args) LocalFree(args);
    init_log();
    if (!quiet && !diagnose && !selected_language && !choose_language(instance)) return 0;
    WCHAR message[1024];
    typedef LONG (WINAPI *GetVersion)(OSVERSIONINFOW *);
    GetVersion version_fn = (GetVersion)GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion");
    OSVERSIONINFOW version = {0}; version.dwOSVersionInfoSize = sizeof version;
    if (version_fn && version_fn(&version) == 0) {
        _snwprintf(message, 1023, L"Windows %lu.%lu build %lu", version.dwMajorVersion, version.dwMinorVersion, version.dwBuildNumber);
        trace(message);
    }
    SYSTEM_INFO info;
    GetNativeSystemInfo(&info);
    _snwprintf(message, 1023, L"Native processor architecture=%u (9=AMD64, 12=ARM64)", info.wProcessorArchitecture);
    trace(message);
    if (info.wProcessorArchitecture != PROCESSOR_ARCHITECTURE_AMD64)
        return fail(local_text(L"این بسته به ویندوز ۶۴ بیتی روی پردازندهٔ Intel یا AMD نیاز دارد.", L"This package requires x64 Windows (Intel/AMD).", L"تتطلب هذه الحزمة Windows ‏64 بت على معالج Intel أو AMD."), ERROR_BAD_EXE_FORMAT);

    HKEY key;
    DWORD release = 0, bytes = sizeof release, kind = 0;
    LONG registry = RegOpenKeyExW(HKEY_LOCAL_MACHINE,
        L"SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full", 0, KEY_READ | KEY_WOW64_64KEY, &key);
    if (registry == ERROR_SUCCESS) {
        registry = RegQueryValueExW(key, L"Release", NULL, &kind, (BYTE *)&release, &bytes);
        RegCloseKey(key);
    }
    _snwprintf(message, 1023, L".NET Framework Release=%lu; registry result=%ld; minimum=528040 (4.8)", release, registry);
    trace(message);
    if (registry != ERROR_SUCCESS || kind != REG_DWORD || release < 528040)
        return fail(local_text(L"پیش‌نیاز .NET Framework 4.8 یا بالاتر نصب نیست.\nhttps://dotnet.microsoft.com/download/dotnet-framework/net48", L".NET Framework 4.8 or later is required.\nhttps://dotnet.microsoft.com/download/dotnet-framework/net48", L"يلزم تثبيت .NET Framework 4.8 أو أحدث.\nhttps://dotnet.microsoft.com/download/dotnet-framework/net48"), 0x20000001u);

    HRSRC resource = FindResourceW(instance, MAKEINTRESOURCEW(101), RT_RCDATA);
    if (!resource) return fail(local_text(L"بستهٔ داخلی نصب پیدا نشد؛ فایل را دوباره دانلود کنید.", L"Installer payload missing; download again.", L"حزمة التثبيت الداخلية غير موجودة؛ أعد التنزيل."), GetLastError());
    DWORD size = SizeofResource(instance, resource);
    const unsigned char *data = (const unsigned char *)LockResource(LoadResource(instance, resource));
    if (!data || !size || !valid_payload(data, size))
        return fail(local_text(L"فایل نصب ناقص یا خراب است؛ دوباره دانلود کنید.", L"Installer integrity check failed; download again.", L"فشل التحقق من سلامة المثبت؛ أعد التنزيل."), ERROR_CRC);
    trace(L"Embedded managed installer SHA256 verified");

    static WCHAR temp[4096], directory[4096], inner[4096], config[4096];
    DWORD temp_length = GetTempPathW(4096, temp);
    if (!temp_length || temp_length > 3800) return fail(local_text(L"پوشهٔ موقت در دسترس نیست.", L"TEMP directory is unavailable.", L"مجلد TEMP غير متاح."), ERROR_DIRECTORY);
    BOOL created = FALSE;
    for (int attempt = 0; attempt < 5 && !created; attempt++) {
        unsigned char random[16]; WCHAR suffix[33];
        if (BCryptGenRandom(NULL, random, sizeof random, BCRYPT_USE_SYSTEM_PREFERRED_RNG) < 0)
            return fail(local_text(L"ساخت مسیر امن نصب ممکن نشد.", L"Cannot generate a private staging path.", L"تعذر إنشاء مسار تثبيت خاص."), ERROR_GEN_FAILURE);
        static const WCHAR hex[] = L"0123456789abcdef";
        for (int i = 0; i < 16; i++) {
            suffix[i * 2] = hex[random[i] >> 4]; suffix[i * 2 + 1] = hex[random[i] & 15];
        }
        suffix[32] = 0;
        _snwprintf(directory, 4095, L"%lsZRMM-Setup-%ls", temp, suffix);
        created = CreateDirectoryW(directory, NULL);
    }
    if (!created) return fail(local_text(L"ساخت پوشهٔ نصب ممکن نشد.", L"Cannot create installer staging directory.", L"تعذر إنشاء مجلد التثبيت."), GetLastError());
    _snwprintf(inner, 4095, L"%ls\\ZRMM-Studio-Setup.exe", directory);
    _snwprintf(config, 4095, L"%ls.config", inner);
    int result = 1;
    if (!write_new(inner, data, size)) {
        result = fail(local_text(L"نوشتن فایل نصب ممکن نشد.", L"Cannot extract managed installer.", L"تعذر استخراج المثبت."), GetLastError());
        goto cleanup;
    }
    static const char configuration[] = "<?xml version=\"1.0\"?><configuration><startup><supportedRuntime version=\"v4.0\" sku=\".NETFramework,Version=v4.8\"/></startup></configuration>";
    if (!write_new(config, configuration, sizeof configuration - 1)) {
        result = fail(local_text(L"نوشتن تنظیمات اجرا ممکن نشد.", L"Cannot write runtime configuration.", L"تعذر كتابة إعدادات التشغيل."), GetLastError());
        goto cleanup;
    }
    trace(L"Managed installer extracted; launching CLR process");
    // wWinMain's tail already excludes the executable and preserves argument quoting.
    size_t command_size = wcslen(inner) + wcslen(tail) + 64;
    WCHAR *command = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, command_size * sizeof(WCHAR));
    if (!command) { result = fail(local_text(L"حافظهٔ کافی برای اجرا موجود نیست.", L"Not enough memory to start the installer.", L"لا توجد ذاكرة كافية لتشغيل المثبت."), ERROR_NOT_ENOUGH_MEMORY); goto cleanup; }
    _snwprintf(command, command_size - 1, L"\"%ls\" %ls", inner, diagnose ? L"--startup-check --silent" : tail);
    STARTUPINFOW startup = {0}; startup.cb = sizeof startup;
    PROCESS_INFORMATION process = {0};
    BOOL started = CreateProcessW(inner, command, NULL, NULL, FALSE, 0, NULL, directory, &startup, &process);
    DWORD launch_error = GetLastError();
    HeapFree(GetProcessHeap(), 0, command);
    if (!started) {
        result = fail(local_text(L"ویندوز نتوانست بخش نصب را اجرا کند.", L"Windows could not launch the managed installer.", L"تعذر على Windows تشغيل المثبت."), launch_error);
        goto cleanup;
    }
    CloseHandle(process.hThread);
    _snwprintf(message, 1023, L"Managed process started, PID=%lu", process.dwProcessId); trace(message);
    DWORD waiting = WaitForSingleObject(process.hProcess, INFINITE), code = 1;
    if (waiting != WAIT_OBJECT_0 || !GetExitCodeProcess(process.hProcess, &code)) code = GetLastError();
    CloseHandle(process.hProcess);
    _snwprintf(message, 1023, L"Managed process exit=%lu (0x%08lX)", code, code); trace(message);
    result = (int)code;
    if (code) fail(local_text(L"بخش نصب با خطا متوقف شد؛ جزئیات در گزارش ثبت شده است.", L"Managed installer stopped; see the log for details.", L"توقف المثبت بسبب خطأ؛ راجع السجل للتفاصيل."), code);
    else if (diagnose) {
        trace(L"DIAGNOSE PASSED: native loader, runtime, payload and managed window construction");
        if (!quiet) {
            _snwprintf(message, 1023, L"آزمون شروع نصب موفق بود.\nStartup diagnostic passed.\n\n%ls", log_path);
            MessageBoxW(NULL, message, L"ZRMM Studio Setup", MB_OK | MB_ICONINFORMATION);
        }
    }
cleanup:
    // Remove only the two known files in the directory we exclusively created.
    DeleteFileW(config);
    DeleteFileW(inner);
    RemoveDirectoryW(directory);
    trace(L"BOOTSTRAP finished");
    return result;
}

void WINAPI mainCRTStartup(void) {
    WCHAR *tail = GetCommandLineW();
    BOOL quoted = FALSE;
    while (*tail) {
        if (*tail == L'"') quoted = !quoted;
        else if (!quoted && (*tail == L' ' || *tail == L'\t')) break;
        tail++;
    }
    while (*tail == L' ' || *tail == L'\t') tail++;
    ExitProcess((UINT)wWinMain(GetModuleHandleW(NULL), NULL, tail, SW_SHOW));
}
