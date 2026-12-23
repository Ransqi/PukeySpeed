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

static DWORD WINAPI Worker(LPVOID unused)
{
    LARGE_INTEGER last;
    LARGE_INTEGER now;
    int spin = 0;
    (void)unused;

    QueryPerformanceCounter(&last);
    while (!g_stop)
    {
        QueryPerformanceCounter(&now);
        if (now.QuadPart < last.QuadPart)
        {
            LONG count = InterlockedIncrement(&g_regressions);
            if (count <= 10)
            {
                printf("REGRESSION %I64d %I64d\n", last.QuadPart, now.QuadPart);
                fflush(stdout);
            }
        }
        last = now;
        spin++;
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
    for (i = 0; i < 2; i++)
    {
        threads[i] = CreateThread(NULL, 0, Worker, NULL, 0, NULL);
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
