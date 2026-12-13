/*
 * Native test for the PacDrive replacement DLL. Loads the DLL the way an emulator does (LoadLibrary +
 * GetProcAddress by name and by ordinal), calls the functions through __stdcall prototypes copied from the
 * SDK's PacDrive.h (a wrong calling convention would unbalance the stack and crash here), and checks what
 * arrives in the shared memory.
 *
 * usage: shim_test.exe <path to PacDrive32.dll or PacDrive64.dll>      exit code 0 = all passed
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <string.h>
#include "../vpd_shared.h"

typedef VOID (__stdcall *CB)(INT);
typedef VOID (__stdcall *PFN_SetCallbacks)(CB, CB);
typedef INT  (__stdcall *PFN_Init)(void);
typedef VOID (__stdcall *PFN_Shutdown)(void);
typedef BOOL (__stdcall *PFN_SetStates)(INT, USHORT);
typedef BOOL (__stdcall *PFN_SetState)(INT, INT, BOOL);
typedef BOOL (__stdcall *PFN_Id)(INT);
typedef BOOL (__stdcall *PFN_Pac64States)(INT, INT, BYTE);
typedef INT  (__stdcall *PFN_GetInt)(INT);
typedef VOID (__stdcall *PFN_GetStr)(INT, PWCHAR);
typedef INT  (__stdcall *PFN_Version)(void);
typedef BOOL (__stdcall *PFN_NoArgs)(void);

static int g_failed = 0;
static int g_checks = 0;

#define CHECK(cond) do { g_checks++; if (!(cond)) { g_failed++; printf("  FAIL line %d: %s\n", __LINE__, #cond); } } while (0)

static const char *kNames[] = {
    "PacSetCallbacks", "PacInitialize", "PacShutdown", "PacSetLEDState", "PacSetLEDStates", "Pac64SetLEDStates",
    "Pac64SetLEDState", "Pac64SetLEDStatesRandom", "Pac64SetLEDIntensities", "Pac64SetLEDIntensity",
    "Pac64SetLEDFadeTime", "Pac64SetLEDFlashSpeeds", "Pac64SetLEDFlashSpeed", "Pac64StartScriptRecording",
    "Pac64StopScriptRecording", "Pac64SetScriptStepDelay", "Pac64RunScript", "Pac64ClearFlash", "Pac64SetDeviceId",
    "PacGetDeviceType", "PacGetVendorId", "PacGetProductId", "PacGetVersionNumber", "PacGetVendorName",
    "PacGetProductName", "PacGetSerialNumber", "PacGetDevicePath", "PacProgramUHid", "PacSetServoStik4Way",
    "PacSetServoStik8Way", "USBButtonConfigurePermanent", "USBButtonConfigureTemporary", "USBButtonConfigureColor",
    "USBButtonGetState"
};

static VpdShared *OpenShared(void)
{
    HANDLE map = OpenFileMappingW(FILE_MAP_ALL_ACCESS, FALSE, VPD_MAPPING_NAME);
    return map ? (VpdShared *)MapViewOfFile(map, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(VpdShared)) : NULL;
}

typedef struct { PFN_SetState setState; int device; int parity; } Worker;

/* Switches every other output of one device on and off many times, and leaves its outputs on. */
static DWORD WINAPI Hammer(LPVOID p)
{
    Worker *w = (Worker *)p;
    int round, bit;

    for (round = 0; round < 20000; round++)
    {
        for (bit = w->parity; bit < 16; bit += 2)
        {
            w->setState(w->device, bit, TRUE);
            w->setState(w->device, bit, FALSE);
        }
    }

    for (bit = w->parity; bit < 16; bit += 2)
    {
        w->setState(w->device, bit, TRUE);
    }

    return 0;
}

int main(int argc, char **argv)
{
    HMODULE dll;
    VpdShared *sh;
    HANDLE changed;
    WCHAR text[256];
    int i;

    PFN_SetCallbacks setCallbacks; PFN_Init init; PFN_Shutdown shutdown; PFN_SetStates setStates; PFN_SetState setState;
    PFN_Pac64States pac64States; PFN_GetInt getType, getVendor, getProduct, getVersion; PFN_GetStr getVendorName,
    getProductName, getSerial, getPath; PFN_Version shimVersion; PFN_NoArgs servo4; PFN_Id pac64Random;

    if (argc < 2) { printf("usage: shim_test <dll>\n"); return 2; }

    SetEnvironmentVariableA("VIRTUAL_PACDRIVE_DEVICES", "2");
    dll = LoadLibraryA(argv[1]);
    if (dll == NULL) { printf("cannot load %s (error %lu)\n", argv[1], GetLastError()); return 2; }

    /* Every SDK function must be exported, by name and by its SDK ordinal. */
    for (i = 0; i < (int)(sizeof(kNames) / sizeof(kNames[0])); i++)
    {
        FARPROC byName = GetProcAddress(dll, kNames[i]);
        FARPROC byOrdinal = GetProcAddress(dll, MAKEINTRESOURCEA(i + 1));
        if (byName == NULL) printf("  missing export %s\n", kNames[i]);
        CHECK(byName != NULL);
        CHECK(byName == byOrdinal);
    }

    setCallbacks = (PFN_SetCallbacks)GetProcAddress(dll, "PacSetCallbacks");
    init = (PFN_Init)GetProcAddress(dll, "PacInitialize");
    shutdown = (PFN_Shutdown)GetProcAddress(dll, "PacShutdown");
    setStates = (PFN_SetStates)GetProcAddress(dll, "PacSetLEDStates");
    setState = (PFN_SetState)GetProcAddress(dll, "PacSetLEDState");
    pac64States = (PFN_Pac64States)GetProcAddress(dll, "Pac64SetLEDStates");
    pac64Random = (PFN_Id)GetProcAddress(dll, "Pac64SetLEDStatesRandom");
    getType = (PFN_GetInt)GetProcAddress(dll, "PacGetDeviceType");
    getVendor = (PFN_GetInt)GetProcAddress(dll, "PacGetVendorId");
    getProduct = (PFN_GetInt)GetProcAddress(dll, "PacGetProductId");
    getVersion = (PFN_GetInt)GetProcAddress(dll, "PacGetVersionNumber");
    getVendorName = (PFN_GetStr)GetProcAddress(dll, "PacGetVendorName");
    getProductName = (PFN_GetStr)GetProcAddress(dll, "PacGetProductName");
    getSerial = (PFN_GetStr)GetProcAddress(dll, "PacGetSerialNumber");
    getPath = (PFN_GetStr)GetProcAddress(dll, "PacGetDevicePath");
    shimVersion = (PFN_Version)GetProcAddress(dll, "VpdShimVersion");
    servo4 = (PFN_NoArgs)GetProcAddress(dll, "PacSetServoStik4Way");
    CHECK(shimVersion != NULL && shimVersion() == ((1L << 16) | 0L));
    if (g_failed) { printf("exports are wrong, stopping\n"); return 1; }

    /* Before PacInitialize there are no devices, exactly like the real DLL. */
    CHECK(setStates(0, 0x1234) == FALSE);
    CHECK(getType(0) == 0);

    setCallbacks(NULL, NULL);
    CHECK(init() == 2);

    sh = OpenShared();
    changed = OpenEventW(SYNCHRONIZE | EVENT_MODIFY_STATE, FALSE, VPD_EVENT_NAME);
    CHECK(sh != NULL);
    CHECK(changed != NULL);
    if (sh == NULL || changed == NULL) { printf("no shared memory, stopping\n"); return 1; }

    CHECK(sh->magic == VPD_MAGIC);
    CHECK(sh->version == VPD_VERSION);
    CHECK(sh->deviceCount == 2);
    CHECK(sh->clientPid == (LONG)GetCurrentProcessId());
    CHECK(WaitForSingleObject(changed, 0) == WAIT_OBJECT_0);        /* PacInitialize signalled      */
    CHECK(WaitForSingleObject(changed, 0) == WAIT_TIMEOUT);         /* auto-reset: one signal       */

    /* device information */
    CHECK(getType(0) == 1 && getType(1) == 1);                       /* DEVICETYPE_PACDRIVE          */
    CHECK(getType(2) == 0 && getType(-1) == 0);
    CHECK(getVendor(0) == 0xd209 && getProduct(0) == 0x1500);
    CHECK(getVersion(0) == 1 && getVersion(1) == 2);
    getVendorName(0, text);  CHECK(wcscmp(text, L"Ultimarc") == 0);
    getProductName(1, text); CHECK(wcsstr(text, L"PacDrive") != NULL);
    getSerial(0, text);      CHECK(wcscmp(text, L"VIRTUAL-001") == 0);
    getSerial(1, text);      CHECK(wcscmp(text, L"VIRTUAL-002") == 0);
    getPath(1, text);        CHECK(wcsstr(text, L"vid_d209&pid_1500") != NULL);

    /* whole-word writes */
    CHECK(setStates(0, 0xA5A5) == TRUE);
    CHECK(sh->leds[0] == 0xA5A5);
    CHECK(sh->leds[1] == 0);
    CHECK(WaitForSingleObject(changed, 0) == WAIT_OBJECT_0);
    CHECK(setStates(1, 0xFFFF) == TRUE);
    CHECK(sh->leds[1] == 0xFFFF);
    CHECK(setStates(1, 0) == TRUE);
    CHECK(sh->leds[1] == 0);
    CHECK(setStates(0, 0) == TRUE);

    /* single-port writes: bit n is output n */
    CHECK(setState(1, 3, TRUE) == TRUE);   CHECK(sh->leds[1] == 0x0008);
    CHECK(setState(1, 15, TRUE) == TRUE);  CHECK(sh->leds[1] == 0x8008);
    CHECK(setState(1, 3, FALSE) == TRUE);  CHECK(sh->leds[1] == 0x8000);
    CHECK(setState(1, 16, TRUE) == TRUE);  CHECK(sh->leds[1] == 0x8000);   /* like the real DLL: ignored but OK */
    CHECK(setState(1, -1, TRUE) == FALSE);
    CHECK(setState(1, 32, TRUE) == FALSE);
    CHECK(setStates(1, 0) == TRUE);

    /* bad ids are refused, never crash */
    CHECK(setStates(2, 1) == FALSE);
    CHECK(setStates(-1, 1) == FALSE);
    CHECK(setStates(0x7fffffff, 1) == FALSE);
    CHECK(setState(99, 0, TRUE) == FALSE);

    /* hardware that is not a PacDrive: the answer is "no" */
    CHECK(pac64States(0, 0, 1) == FALSE);
    CHECK(pac64Random(0) == FALSE);
    CHECK(servo4() == FALSE);

    /* two threads working on different outputs of the same device at the same time: nothing may get lost */
    {
        Worker wa = { setState, 0, 0 };       /* even outputs */
        Worker wb = { setState, 0, 1 };       /* odd outputs  */
        HANDLE t[2];

        setStates(0, 0);
        t[0] = CreateThread(NULL, 0, Hammer, &wa, 0, NULL);
        t[1] = CreateThread(NULL, 0, Hammer, &wb, 0, NULL);
        WaitForMultipleObjects(2, t, TRUE, 60000);
        CloseHandle(t[0]);
        CloseHandle(t[1]);
        CHECK(sh->leds[0] == 0xFFFF);
        setStates(0, 0);
    }

    /* shutdown clears the lamps, releases the client, and the devices are gone until the next PacInitialize */
    CHECK(setStates(0, 0xFFFF) == TRUE);
    shutdown();
    CHECK(sh->leds[0] == 0 && sh->leds[1] == 0);
    CHECK(sh->clientPid == 0);
    CHECK(sh->deviceCount == 0);
    CHECK(setStates(0, 1) == FALSE);
    CHECK(init() == 2);
    CHECK(sh->clientPid == (LONG)GetCurrentProcessId());
    CHECK(setStates(0, 0x00F0) == TRUE);
    CHECK(sh->leds[0] == 0x00F0);

    /* the number of devices comes from the environment (or shim.ini) */
    SetEnvironmentVariableA("VIRTUAL_PACDRIVE_DEVICES", "4");
    CHECK(init() == 4);
    CHECK(getType(3) == 1);
    SetEnvironmentVariableA("VIRTUAL_PACDRIVE_DEVICES", "99");
    CHECK(init() == 8);                                              /* clamped */
    SetEnvironmentVariableA("VIRTUAL_PACDRIVE_DEVICES", "0");
    CHECK(init() == 1);                                              /* clamped */
    SetEnvironmentVariableA("VIRTUAL_PACDRIVE_DEVICES", "2");
    CHECK(init() == 2);

    shutdown();
    FreeLibrary(dll);
    CHECK(sh->clientPid == 0);

    printf("%s: %d checks, %d failed\n", argv[1], g_checks, g_failed);
    return g_failed ? 1 : 0;
}
