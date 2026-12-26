/*
 * Native test subject for the QPC hook. Compiled with Tiny C Compiler as a
 * console x64 executable: QueryPerformanceCounter must be a real KERNEL32
 * import so the injector can find and replace its IAT slot.
 */
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>

static volatile LONG g_stop = 0;
static volatile LONG g_regressions = 0;

/* Debug ring per worker: (possibly hooked) qpc next to an unhooked precise
 * wall clock, so a backwards reading can be classified as a stub artifact or
 * a raw clock anomaly. */
#define RINGN 16
struct RingEntry { LONGLONG qpc; ULONGLONG wall; };
static struct RingEntry g_ring[2][RINGN];

static VOID (WINAPI *pGetSystemTimePreciseAsFileTime)(LPFILETIME) = NULL;

/* Address of the stub's control block, discovered from our own IAT, so a
 * regression handler can compare the caller-visible value with what the stub
 * actually computed (debug builds mirror the return into +64). */
static volatile ULONGLONG g_dataPage = 0;

static void FindStubDataPage(void)
{
    HMODULE mod = GetModuleHandleA(NULL);
    PIMAGE_DOS_HEADER dos = (PIMAGE_DOS_HEADER)(void*)mod;
    PIMAGE_NT_HEADERS nt = (PIMAGE_NT_HEADERS)((BYTE*)mod + dos->e_lfanew);
    DWORD rva = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress;
    PIMAGE_IMPORT_DESCRIPTOR desc = (PIMAGE_IMPORT_DESCRIPTOR)((BYTE*)mod + rva);
    for (; desc->Name != 0; desc++)
    {
        char* name = (char*)mod + desc->Name;
        if (_stricmp(name, "kernel32.dll") != 0)
        {
            continue;
        }
        PIMAGE_THUNK_DATA addr = (PIMAGE_THUNK_DATA)((BYTE*)mod + desc->FirstThunk);
        PIMAGE_THUNK_DATA sym = (PIMAGE_THUNK_DATA)((BYTE*)mod + desc->OriginalFirstThunk);
        for (; sym->u1.Function != 0; sym++, addr++)
        {
            if (sym->u1.Ordinal & IMAGE_ORDINAL_FLAG64)
            {
                continue;
            }
            PIMAGE_IMPORT_BY_NAME byName = (PIMAGE_IMPORT_BY_NAME)((BYTE*)mod + sym->u1.AddressOfData);
            if (strcmp((char*)byName->Name, "QueryPerformanceCounter") == 0)
            {
                ULONGLONG entry = (ULONGLONG)addr->u1.Function;
                ULONGLONG hdr = entry - 0x80;
                if (*(volatile ULONGLONG*)(void*)hdr == 0x3143505150534B50ULL)
                {
                    g_dataPage = *(volatile ULONGLONG*)(void*)(hdr + 16);
                }
                else
                {
                    g_dataPage = 0; /* not hooked yet (or unknown stub) */
                }
                return;
            }
        }
    }
}

static void RingPush(int w, int *count, LONGLONG qpc)
{
    FILETIME ft;
    LARGE_INTEGER li;
    int idx = (*count)++ % RINGN;
    if (pGetSystemTimePreciseAsFileTime != NULL)
    {
        pGetSystemTimePreciseAsFileTime(&ft);
    }
    else
    {
        GetSystemTimeAsFileTime(&ft);
    }
    li.LowPart = ft.dwLowDateTime;
    li.HighPart = ft.dwHighDateTime;
    g_ring[w][idx].qpc = qpc;
    g_ring[w][idx].wall = (ULONGLONG)li.QuadPart;
}

static DWORD WINAPI Worker(LPVOID param)
{
    int w = (int)(ULONG_PTR)param;
    LARGE_INTEGER last;
    LARGE_INTEGER now;
    int spin = 0;
    int ringCount = 0;

    QueryPerformanceCounter(&last);
    while (!g_stop)
    {
        BOOL ok = QueryPerformanceCounter(&now);
        if (now.QuadPart < last.QuadPart)
        {
            LONG count = InterlockedIncrement(&g_regressions);
            if (count <= 10)
            {
                /* Read the control block and wall clock BEFORE any printf:
                 * pipe writes block for milliseconds and the values would be
                 * overwritten by concurrent calls. */
                FILETIME ft;
                LARGE_INTEGER li;
                ULONGLONG pairR = 0, pairVbits = 0, lastRet = 0;
                int havePair = 0;
                pGetSystemTimePreciseAsFileTime(&ft);
                li.LowPart = ft.dwLowDateTime;
                li.HighPart = ft.dwHighDateTime;
                FindStubDataPage();
                if (g_dataPage != 0)
                {
                    pairR = *(volatile ULONGLONG*)(void*)(g_dataPage + 48);
                    pairVbits = *(volatile ULONGLONG*)(void*)(g_dataPage + 56);
                    lastRet = *(volatile ULONGLONG*)(void*)(g_dataPage + 64);
                    havePair = 1;
                }
                printf("REGRESSION %I64d %I64d ok=%ld err=%ld\n",
                       last.QuadPart, now.QuadPart, (long)ok, (long)GetLastError());
                printf("  WALLNOW %I64u\n", (ULONGLONG)li.QuadPart);
                if (havePair)
                {
                    double pairV = *(double*)&pairVbits;
                    ULONGLONG dbgR = *(volatile ULONGLONG*)(void*)(g_dataPage + 72);
                    ULONGLONG dbgV = *(volatile ULONGLONG*)(void*)(g_dataPage + 80);
                    ULONGLONG dbgR9 = *(volatile ULONGLONG*)(void*)(g_dataPage + 88);
                    printf("  PAIR r=%I64d v=%I64f lastReturn=%I64u dbgLoadR=%I64d dbgLoadV=%I64f dbgR9=%I64d\n",
                           (LONGLONG)pairR, pairV, lastRet, (LONGLONG)dbgR,
                           *(double*)&dbgV, (LONGLONG)dbgR9);
                }
                else
                {
                    printf("  PAIR (no stub header at IAT)\n");
                }
                {
                    int k, base;
                    base = ringCount;
                    for (k = 0; k < RINGN; k++)
                    {
                        int j = (base + k) % RINGN;
                        printf("  RING %I64d %I64u\n", g_ring[w][j].qpc, g_ring[w][j].wall);
                    }
                }
                fflush(stdout);
            }
        }
        last = now;
        spin++;
        if ((spin & 0x3F) == 0)
        {
            RingPush(w, &ringCount, now.QuadPart);
        }
        if ((spin & 0xFFF) == 0)
        {
            Sleep(0);
        }
    }
    return 0;
}

int main(int argc, char **argv)
{
    int seconds = 180;
    ULONGLONG end;
    HANDLE threads[2];
    int i;

    if (argc > 1)
    {
        seconds = atoi(argv[1]);
    }
    pGetSystemTimePreciseAsFileTime = (VOID (WINAPI *)(LPFILETIME))
        (ULONG_PTR)GetProcAddress(GetModuleHandleA("kernel32.dll"), "GetSystemTimePreciseAsFileTime");
    FindStubDataPage();
    for (i = 0; i < 2; i++)
    {
        threads[i] = CreateThread(NULL, 0, Worker, (LPVOID)(ULONG_PTR)i, 0, NULL);
    }

    printf("READY %lu\n", (unsigned long)GetCurrentProcessId());
    fflush(stdout);

    end = (ULONGLONG)GetTickCount() + (ULONGLONG)seconds * 1000ULL;
    while ((ULONGLONG)GetTickCount() < end)
    {
        LARGE_INTEGER now;
        QueryPerformanceCounter(&now);
        printf("DATA %I64d %lu\n", now.QuadPart, (unsigned long)GetTickCount());
        fflush(stdout);
        Sleep(100);
    }

    InterlockedExchange(&g_stop, 1);
    for (i = 0; i < 2; i++)
    {
        WaitForSingleObject(threads[i], 2000);
        CloseHandle(threads[i]);
    }
    printf("DONE errors=%ld\n", (long)g_regressions);
    fflush(stdout);
    return 0;
}
