/*
 * shim_drive - drives the PacDrive replacement DLL the way a fruit machine emulator would, and keeps the lamps lit for a while,
 * so the Virtual PacDrive application (or a test) can look at them from the outside.
 *
 *   shim_drive <path to PacDrive32.dll or PacDrive64.dll> [hold-milliseconds]
 *
 * It prints one line "READY devices=N" when the lamps are set (device 1 = 0xA5A5, device 2 = 0x5A5A, device 3 and up = 0x0001 << id),
 * waits, then shuts the DLL down like a well-behaved program. Exit code 0 = fine. Doubles as a stand-in for MFME when you want to
 * see the lamps of the deck move without MFME.
 */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>

typedef int  (__stdcall *PFN_INIT)(void);
typedef void (__stdcall *PFN_SHUTDOWN)(void);
typedef BOOL (__stdcall *PFN_STATES)(int, USHORT);
typedef BOOL (__stdcall *PFN_STATE)(int, int, BOOL);

int main(int argc, char **argv)
{
    HMODULE dll;
    PFN_INIT init;
    PFN_SHUTDOWN shutdown;
    PFN_STATES set_states;
    PFN_STATE set_state;
    DWORD hold = argc > 2 ? (DWORD)atoi(argv[2]) : 1500;
    int devices, id;

    if (argc < 2)
    {
        fprintf(stderr, "usage: shim_drive <dll> [hold-ms]\n");
        return 2;
    }

    dll = LoadLibraryA(argv[1]);
    if (!dll)
    {
        fprintf(stderr, "cannot load %s (error %lu)\n", argv[1], GetLastError());
        return 3;
    }

    init = (PFN_INIT)GetProcAddress(dll, "PacInitialize");
    shutdown = (PFN_SHUTDOWN)GetProcAddress(dll, "PacShutdown");
    set_states = (PFN_STATES)GetProcAddress(dll, "PacSetLEDStates");
    set_state = (PFN_STATE)GetProcAddress(dll, "PacSetLEDState");
    if (!init || !shutdown || !set_states || !set_state)
    {
        fprintf(stderr, "the DLL lacks one of the PacDrive functions\n");
        return 4;
    }

    devices = init();
    for (id = 0; id < devices; id++)
    {
        USHORT pattern = id == 0 ? 0xA5A5 : id == 1 ? 0x5A5A : (USHORT)(1u << (id & 15));
        if (!set_states(id, pattern))
        {
            fprintf(stderr, "PacSetLEDStates(%d) failed\n", id);
            return 5;
        }
    }

    /* One single output on top, the way MFME switches lamps one at a time. */
    if (devices > 0 && !set_state(0, 1, TRUE))
    {
        fprintf(stderr, "PacSetLEDState failed\n");
        return 6;
    }

    printf("READY devices=%d\n", devices);
    fflush(stdout);

    Sleep(hold);
    shutdown();
    FreeLibrary(dll);
    return 0;
}
