/*
 * Virtual PacDrive - replacement for Ultimarc's PacDrive32.dll / PacDrive64.dll.
 *
 * A program that drives cabinet lamps through the PacDrive SDK (MFME, for one) loads this DLL instead of the
 * real one. It exports exactly the same functions (same names, same ordinals, same __stdcall signatures as
 * the SDK's PacDrive.def / PacDrive.h) and pretends to be N PacDrives of 16 outputs each (2 by default). It
 * talks to no USB device: every LED state goes to a small named shared-memory block (vpd_shared.h) which the
 * Virtual PacDrive application mirrors onto a Stream Deck.
 *
 * Deliberately simple, because it runs inside somebody else's emulator:
 *   - no threads, no windows, no work in DllMain except bookkeeping,
 *   - lock-free (Interlocked) writes, so a call costs well under a microsecond,
 *   - never fails the host: if the shared memory cannot be created the calls still report success.
 *
 * API compatible with the PacDrive SDK by Ben Baker (headsoft.com.au), MIT licence - see NOTICE.txt.
 *
 * Settings (all optional):
 *   environment VIRTUAL_PACDRIVE_DEVICES=n         number of virtual PacDrives, 1..8
 *   %APPDATA%\VirtualPacDrive\shim.ini  [shim] devices=n   (written by the application)
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <sddl.h>
#include "vpd_shared.h"

#define SHIM_VERSION ((1L << 16) | 0L)          /* 1.0 */
#define DEFAULT_DEVICES 2

#define VID_ULTIMARC   0xd209
#define PID_PACDRIVE   0x1500

enum
{
    DEVICETYPE_UNKNOWN,
    DEVICETYPE_PACDRIVE,
    DEVICETYPE_UHID,
    DEVICETYPE_BLUEHID,
    DEVICETYPE_NANOLED,
    DEVICETYPE_PACLED64,
    DEVICETYPE_IPACULTIMATEIO,
    DEVICETYPE_SERVOSTIK,
    DEVICETYPE_USBBUTTON
};

typedef VOID (__stdcall *USBDEVICE_ATTACHED_CALLBACK)(INT id);
typedef VOID (__stdcall *USBDEVICE_REMOVED_CALLBACK)(INT id);

#define API(type) type __stdcall

static INIT_ONCE g_once = INIT_ONCE_STATIC_INIT;
static HANDLE g_map = NULL;
static HANDLE g_event = NULL;
static VpdShared *g_shared = NULL;                 /* NULL: no sharing, calls still succeed            */
static volatile LONG g_deviceCount = 0;            /* 0 until PacInitialize, like the real DLL          */
static USBDEVICE_ATTACHED_CALLBACK g_attached = NULL;
static USBDEVICE_REMOVED_CALLBACK g_removed = NULL;

/* ------------------------------------------------------------------------------------------------------ */
/* Shared memory                                                                                           */
/* ------------------------------------------------------------------------------------------------------ */

static BOOL CALLBACK CreateShared(PINIT_ONCE once, PVOID param, PVOID *context)
{
    SECURITY_ATTRIBUTES sa;
    PSECURITY_DESCRIPTOR sd = NULL;
    VpdShared *view;

    (void)once; (void)param; (void)context;

    sa.nLength = sizeof(sa);
    sa.lpSecurityDescriptor = NULL;
    sa.bInheritHandle = FALSE;

    /* Same user, any integrity level: an emulator started "as administrator" and the application started
       normally (or the other way round) must still be able to open each other's objects. */
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(
            L"D:(A;;GA;;;AU)(A;;GA;;;SY)(A;;GA;;;BA)", SDDL_REVISION_1, &sd, NULL))
    {
        sa.lpSecurityDescriptor = sd;
    }

    g_map = CreateFileMappingW(INVALID_HANDLE_VALUE, &sa, PAGE_READWRITE, 0, sizeof(VpdShared), VPD_MAPPING_NAME);
    if (g_map != NULL)
    {
        view = (VpdShared *)MapViewOfFile(g_map, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(VpdShared));
        if (view != NULL)
        {
            if (view->magic != VPD_MAGIC)
            {
                view->version = VPD_VERSION;
                InterlockedExchange(&view->magic, VPD_MAGIC);
            }

            g_shared = view;
        }
    }

    g_event = CreateEventW(&sa, FALSE, FALSE, VPD_EVENT_NAME);

    if (sd != NULL)
    {
        LocalFree(sd);
    }

    return TRUE;
}

static VpdShared *Shared(void)
{
    InitOnceExecuteOnce(&g_once, CreateShared, NULL, NULL);
    return g_shared;
}

static void Touch(VpdShared *sh)
{
    InterlockedIncrement(&sh->sequence);
    if (g_event != NULL)
    {
        SetEvent(g_event);
    }
}

static int ConfiguredDeviceCount(void)
{
    WCHAR text[16];
    WCHAR path[MAX_PATH];
    DWORD n;
    int count = DEFAULT_DEVICES;

    n = GetEnvironmentVariableW(L"VIRTUAL_PACDRIVE_DEVICES", text, 16);
    if (n > 0 && n < 16)
    {
        count = 0;
        for (n = 0; text[n] >= L'0' && text[n] <= L'9'; n++)
        {
            count = count * 10 + (text[n] - L'0');
        }
    }
    else
    {
        n = GetEnvironmentVariableW(L"APPDATA", path, MAX_PATH - 48);
        if (n > 0 && n < MAX_PATH - 48)
        {
            lstrcatW(path, L"\\VirtualPacDrive\\shim.ini");
            count = (int)GetPrivateProfileIntW(L"shim", L"devices", DEFAULT_DEVICES, path);
        }
    }

    if (count < 1) count = 1;
    if (count > VPD_MAX_DEVICES) count = VPD_MAX_DEVICES;
    return count;
}

/* The process that initialised the DLL is gone (shutdown, FreeLibrary, exit): leave the lamps dark. */
static void Release(void)
{
    VpdShared *sh = g_shared;
    int i;

    g_deviceCount = 0;
    if (sh == NULL)
    {
        return;
    }

    if (sh->clientPid == (LONG)GetCurrentProcessId())
    {
        for (i = 0; i < VPD_MAX_DEVICES; i++)
        {
            InterlockedExchange(&sh->leds[i], 0);
        }

        InterlockedExchange(&sh->deviceCount, 0);
        InterlockedExchange(&sh->clientPid, 0);
        Touch(sh);
    }
}

static BOOL ValidId(INT id)
{
    return id >= 0 && id < g_deviceCount;
}

BOOL APIENTRY DllMain(HINSTANCE module, DWORD reason, LPVOID reserved)
{
    switch (reason)
    {
        case DLL_PROCESS_ATTACH:
            DisableThreadLibraryCalls(module);
            break;

        case DLL_PROCESS_DETACH:
            Release();
            if (reserved == NULL)                  /* FreeLibrary: give the objects back */
            {
                if (g_shared != NULL) UnmapViewOfFile(g_shared);
                if (g_map != NULL) CloseHandle(g_map);
                if (g_event != NULL) CloseHandle(g_event);
                g_shared = NULL; g_map = NULL; g_event = NULL;
            }
            break;
    }

    return TRUE;
}

/* ------------------------------------------------------------------------------------------------------ */
/* PacDrive API: the part that does something                                                              */
/* ------------------------------------------------------------------------------------------------------ */

API(VOID) PacSetCallbacks(USBDEVICE_ATTACHED_CALLBACK attached, USBDEVICE_REMOVED_CALLBACK removed)
{
    /* The virtual devices are always there: nothing is ever plugged in or pulled out. */
    g_attached = attached;
    g_removed = removed;
}

API(INT) PacInitialize(void)
{
    VpdShared *sh = Shared();
    int count = ConfiguredDeviceCount();
    int i;

    g_deviceCount = count;

    if (sh != NULL)
    {
        LONG pid = (LONG)GetCurrentProcessId();

        /* Lamps left lit by a program that crashed must not light up the next session. */
        if (sh->clientPid != pid)
        {
            for (i = 0; i < VPD_MAX_DEVICES; i++)
            {
                InterlockedExchange(&sh->leds[i], 0);
            }
        }

        InterlockedExchange(&sh->deviceCount, count);
        InterlockedExchange(&sh->clientPid, pid);
        InterlockedExchange(&sh->shimVersion, SHIM_VERSION);
        Touch(sh);
    }

    return count;
}

API(VOID) PacShutdown(void)
{
    Release();
}

API(BOOL) PacSetLEDStates(INT id, USHORT data)
{
    VpdShared *sh;

    if (!ValidId(id))
    {
        return FALSE;
    }

    sh = Shared();
    if (sh != NULL)
    {
        InterlockedExchange(&sh->leds[id], (LONG)data);
        Touch(sh);
    }

    return TRUE;
}

API(BOOL) PacSetLEDState(INT id, INT port, BOOL state)
{
    VpdShared *sh;

    if (!ValidId(id) || port < 0 || port > 31)
    {
        return FALSE;
    }

    sh = Shared();
    if (sh != NULL)
    {
        /* The real DLL does "state |= 1 << port" on a USHORT: ports 16..31 change nothing but still succeed. */
        if (port < 16)
        {
            LONG bit = 1L << port;
            LONG old, wanted;

            do
            {
                old = sh->leds[id];
                wanted = state ? (old | bit) : (old & ~bit);
                wanted &= 0xFFFF;
            } while (InterlockedCompareExchange(&sh->leds[id], wanted, old) != old);
        }

        Touch(sh);
    }

    return TRUE;
}

/* ------------------------------------------------------------------------------------------------------ */
/* Device information: every virtual device is a plain 16-output PacDrive                                  */
/* ------------------------------------------------------------------------------------------------------ */

static void CopyText(PWCHAR target, const WCHAR *source)
{
    int i;

    if (target == NULL)
    {
        return;
    }

    for (i = 0; i < 255 && source[i] != 0; i++)
    {
        target[i] = source[i];
    }

    target[i] = 0;
}

API(INT) PacGetDeviceType(INT id)      { return ValidId(id) ? DEVICETYPE_PACDRIVE : DEVICETYPE_UNKNOWN; }
API(INT) PacGetVendorId(INT id)        { return ValidId(id) ? VID_ULTIMARC : 0; }
API(INT) PacGetProductId(INT id)       { return ValidId(id) ? PID_PACDRIVE : 0; }
API(INT) PacGetVersionNumber(INT id)   { return ValidId(id) ? id + 1 : 0; }

API(VOID) PacGetVendorName(INT id, PWCHAR name)
{
    CopyText(name, ValidId(id) ? L"Ultimarc" : L"");
}

API(VOID) PacGetProductName(INT id, PWCHAR name)
{
    CopyText(name, ValidId(id) ? L"PacDrive Virtual" : L"");
}

API(VOID) PacGetSerialNumber(INT id, PWCHAR serial)
{
    WCHAR text[16] = L"VIRTUAL-000";

    if (!ValidId(id))
    {
        CopyText(serial, L"");
        return;
    }

    text[10] = (WCHAR)(L'1' + id);              /* VPD_MAX_DEVICES is 8: one digit is enough */
    CopyText(serial, text);
}

API(VOID) PacGetDevicePath(INT id, PWCHAR path)
{
    WCHAR text[64] = L"\\\\?\\hid#vid_d209&pid_1500#virtual-pacdrive-0";

    if (!ValidId(id))
    {
        CopyText(path, L"");
        return;
    }

    text[43] = (WCHAR)(L'1' + id);
    text[44] = 0;
    CopyText(path, text);
}

API(INT) VpdShimVersion(void)
{
    return SHIM_VERSION;
}

/* ------------------------------------------------------------------------------------------------------ */
/* Everything else in the SDK belongs to other hardware (PacLED64, Nano-LED, U-HID programming, ServoStik, */
/* USB Button). A PacDrive answers all of it with "no", and so does this.                                  */
/* ------------------------------------------------------------------------------------------------------ */

API(BOOL) Pac64SetLEDStates(INT id, INT group, BYTE data)                  { (void)id; (void)group; (void)data; return FALSE; }
API(BOOL) Pac64SetLEDState(INT id, INT group, INT port, BOOL state)        { (void)id; (void)group; (void)port; (void)state; return FALSE; }
API(BOOL) Pac64SetLEDStatesRandom(INT id)                                  { (void)id; return FALSE; }
API(BOOL) Pac64SetLEDIntensities(INT id, PBYTE data)                       { (void)id; (void)data; return FALSE; }
API(BOOL) Pac64SetLEDIntensity(INT id, INT port, BYTE intensity)           { (void)id; (void)port; (void)intensity; return FALSE; }
API(BOOL) Pac64SetLEDFadeTime(INT id, BYTE fadeTime)                       { (void)id; (void)fadeTime; return FALSE; }
API(BOOL) Pac64SetLEDFlashSpeeds(INT id, BYTE flashSpeed)                  { (void)id; (void)flashSpeed; return FALSE; }
API(BOOL) Pac64SetLEDFlashSpeed(INT id, INT port, BYTE flashSpeed)         { (void)id; (void)port; (void)flashSpeed; return FALSE; }
API(BOOL) Pac64StartScriptRecording(INT id)                                { (void)id; return FALSE; }
API(BOOL) Pac64StopScriptRecording(INT id)                                 { (void)id; return FALSE; }
API(BOOL) Pac64SetScriptStepDelay(INT id, BYTE stepDelay)                  { (void)id; (void)stepDelay; return FALSE; }
API(BOOL) Pac64RunScript(INT id)                                           { (void)id; return FALSE; }
API(BOOL) Pac64ClearFlash(INT id)                                          { (void)id; return FALSE; }
API(BOOL) Pac64SetDeviceId(INT id, INT newId)                              { (void)id; (void)newId; return FALSE; }
API(BOOL) PacProgramUHid(INT id, PCHAR filePath)                           { (void)id; (void)filePath; return FALSE; }
API(BOOL) PacSetServoStik4Way(void)                                        { return FALSE; }
API(BOOL) PacSetServoStik8Way(void)                                        { return FALSE; }
API(BOOL) USBButtonConfigurePermanent(INT id, PBYTE data)                  { (void)id; (void)data; return FALSE; }
API(BOOL) USBButtonConfigureTemporary(INT id, PBYTE data)                  { (void)id; (void)data; return FALSE; }
API(BOOL) USBButtonConfigureColor(INT id, BYTE red, BYTE green, BYTE blue) { (void)id; (void)red; (void)green; (void)blue; return FALSE; }
API(BOOL) USBButtonGetState(INT id, PBOOL state)                           { (void)id; (void)state; return FALSE; }
