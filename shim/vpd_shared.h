/*
 * Virtual PacDrive - state shared between the PacDrive replacement DLL (running inside MFME or any other
 * program that loads PacDrive32.dll / PacDrive64.dll) and the Virtual PacDrive application.
 *
 * One small named file mapping plus one named event. The DLL only ever writes; the application reads, and
 * creates both objects itself when it happens to start first. The layout is identical for the 32-bit and
 * the 64-bit DLL (only 32-bit fields), and must stay in step with the slot numbers in
 * src/VirtualPacDrive.Core/Mfme/SharedState.cs (checked by the tests: ShimEndToEndTests).
 */
#ifndef VPD_SHARED_H
#define VPD_SHARED_H

#include <windows.h>

#define VPD_MAGIC        0x43415056L   /* "VPAC" */
#define VPD_VERSION      1L
#define VPD_MAX_DEVICES  8
#define VPD_MAPPING_NAME L"Local\\VirtualPacDrive.State.v1"
#define VPD_EVENT_NAME   L"Local\\VirtualPacDrive.Changed.v1"

/* Everything is a 32-bit LONG so every access is a plain aligned Interlocked operation. */
typedef struct VpdShared
{
    volatile LONG magic;                    /* VPD_MAGIC once initialised                            */
    volatile LONG version;                  /* VPD_VERSION                                           */
    volatile LONG deviceCount;              /* virtual devices announced by the last PacInitialize   */
    volatile LONG clientPid;                /* process that called PacInitialize; 0 after PacShutdown */
    volatile LONG sequence;                 /* incremented on every change, wraps                     */
    volatile LONG shimVersion;              /* version of the DLL that wrote last (major<<16|minor)   */
    volatile LONG reserved[2];
    volatile LONG leds[VPD_MAX_DEVICES];    /* low 16 bits: output n of the device is bit n           */
} VpdShared;                                /* 16 * 4 = 64 bytes                                      */

#endif
