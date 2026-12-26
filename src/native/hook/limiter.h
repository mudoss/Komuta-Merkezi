#pragma once
#include <windows.h>
#include <immintrin.h>
#ifndef CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
#define CREATE_WAITABLE_TIMER_HIGH_RESOLUTION 0x00000002
#endif
// Melez bekleme: uzun kısım yüksek çözünürlüklü zamanlayıcıda, son ~0,5 ms döngüde.
class Limiter {
    HANDLE timer_ = nullptr;
    LONGLONG freq_ = 0, next_ = 0;
public:
    static LONGLONG Now() { LARGE_INTEGER t; QueryPerformanceCounter(&t); return t.QuadPart; }
    LONGLONG Freq() {
        if (!freq_) { LARGE_INTEGER f; QueryPerformanceFrequency(&f); freq_ = f.QuadPart; }
        return freq_;
    }
    void Wait(double fps) {
        if (fps < 1.0) { next_ = 0; return; }
        const LONGLONG period = (LONGLONG)(Freq() / fps), spin = Freq() / 2000;
        LONGLONG now = Now();
        // İlk kare, sınır değişimi veya büyük takılma: birikmiş borcu kapatmaya çalışma.
        if (!next_ || now - next_ > period || next_ - now > period) { next_ = now + period; return; }
        if (!timer_) {
            timer_ = CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
            if (!timer_) timer_ = CreateWaitableTimerW(nullptr, TRUE, nullptr); // eski Windows 10
        }
        if (timer_ && next_ - now > spin) {
            LARGE_INTEGER due;
            due.QuadPart = -((next_ - now - spin) * 10000000LL / Freq());
            if (SetWaitableTimer(timer_, &due, 0, nullptr, nullptr, FALSE)) WaitForSingleObject(timer_, 1000);
        }
        while (Now() < next_) _mm_pause();
        next_ += period;
    }
};
