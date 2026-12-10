// AI Mogul Steam build 27220342, Windows x64 only.
// RuntimeAdapter validates the image hash and the enclosing managed methods first.
#include "safetyhook.hpp"
#include <array>
#include <cmath>
#include <cstdint>

namespace {
using Address = std::uintptr_t;
using Adjust = double (*)(Address sim, Address company, int operation, double original);
Adjust adjust;
std::array<SafetyHookMid, 16> hooks;
struct CompanyCall { Address sim{}, company{}; };
thread_local std::array<CompanyCall, 6> skillCalls;

// The compiler inlines TeamSkill in these gameplay paths. Capture its actual
// receiver and company at the call to EnsureStaff immediately before the lookup.
template<int I> void capture(SafetyHookContext& ctx) {
    skillCalls[I] = {ctx.rcx, ctx.rdx};
}
template<int I, safetyhook::Xmm SafetyHookContext::*Result> void finish(SafetyHookContext& ctx) {
    auto call = skillCalls[I];
    skillCalls[I] = {};
    if (call.sim && call.company && ctx.rax) {
        auto& skill = (ctx.*Result).f64[0];
        skill = adjust(call.sim, call.company, 10 + I, skill);
    }
}
void payroll(SafetyHookContext& ctx) {
    // ExpensesOf has computed nominal payroll. Scale only the amount being booked.
    ctx.xmm0.f64[0] = adjust(ctx.rdi, ctx.r13, 1, ctx.xmm0.f64[0]);
}
void ordinaryHiring(SafetyHookContext& ctx) {
    // DailyHiring has computed the unit fee and loaded cash into a scratch register.
    // The next instructions calculate min(vacancies,100000,floor(cash/max(1,fee*1.2))).
    auto& fee = ctx.xmm8.f64[0];
    const auto original = fee;
    fee = adjust(ctx.r13, ctx.rax, 2, fee);
    if (original > 0 && fee == 0)
        ctx.xmm1.f64[0] = ctx.xmm13.f64[0]; // Existing 100000 cap. Company.cash is untouched.
}
void rushCost(SafetyHookContext& ctx) {
    // QuoteRush stores its computed cost here, before checking cash.
    // The managed QuoteRush entry hook supplies the simulation and company.
    auto& cost = ctx.xmm9.f64[0];
    cost = adjust(0, 0, 3, cost);
}
void plantFirmFraction(SafetyHookContext& ctx) {
    // PlantFirmMW has checked that this plant is operational and belongs to the requested site.
    // Replace the firm fraction just before the game multiplies it by installed nameplate MW.
    auto& fraction = ctx.xmm0.f64[0];
    fraction = adjust(0, ctx.rbx, 4, fraction);
}
}

extern "C" __declspec(dllexport) int InstallEconomySites(Address module, Adjust callback, int group) {
    adjust = callback;
    auto install = [&](int slot, Address rva, safetyhook::MidHookFn fn) {
        hooks[slot] = safetyhook::create_mid(reinterpret_cast<void*>(module + rva), fn);
        return static_cast<bool>(hooks[slot]);
    };
    try {
        if (group == 1) return install(0, 0x2EB239, payroll);
        if (group == 2) return install(1, 0x30328E, ordinaryHiring);
        if (group == 4) return install(14, 0x2B4FD4, rushCost);
        if (group == 5) return install(15, 0x2B65C1, plantFirmFraction);
        // Each end is the join after the exact team.skill load and vanilla fallback.
        // Each pair applies only within its own native method on its own thread.
        if (group == 3 && install(2,0x2C97B9,capture<0>) && install(3,0x2C9878,finish<0,&SafetyHookContext::xmm9>)
            && install(4,0x2EFBDE,capture<1>) && install(5,0x2EFC96,finish<1,&SafetyHookContext::xmm0>)
            && install(6,0x35D0B5,capture<2>) && install(7,0x35D166,finish<2,&SafetyHookContext::xmm7>)
            && install(8,0x3A9A79,capture<3>) && install(9,0x3A9B39,finish<3,&SafetyHookContext::xmm6>)
            && install(10,0x407168,capture<4>) && install(11,0x407216,finish<4,&SafetyHookContext::xmm6>)
            && install(12,0x44923D,capture<5>) && install(13,0x4492FB,finish<5,&SafetyHookContext::xmm0>)) return 1;
    } catch (...) { /* A disabled capability keeps its original result. */ }
    return 0;
}
