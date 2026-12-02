#include "watcher_startup_status.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <algorithm>
#include <cwchar>

namespace WatcherStartup {
namespace {

constexpr DWORD refresh_ms = 100;
constexpr int title_size = 17;
constexpr int base_height = 40;
constexpr int margin = 18;
constexpr wchar_t window_class[] = L"WatcherStartupStatus";

std::atomic<bool> running{ false };
std::atomic<bool> audit{ false };
bool audit_requested = false;
std::atomic<unsigned> shaders{ 0 };
std::atomic<unsigned> pipelines{ 0 };
std::atomic<uint64_t> required_ready{ 0 };
thread_local WorkTiming *current_work = nullptr;

struct Appearance {
	bool chinese = false;
	int scale = 100;
};

std::atomic<Appearance> appearance;
HANDLE stop_event = nullptr;
HANDLE window_thread = nullptr;
ULONGLONG started_at = 0;

struct DisplayState {
	bool compiling;
	bool creating;
	Appearance font;
	ULONGLONG seconds;
	UINT dpi;

	bool operator==(const DisplayState &p_other) const {
		return compiling == p_other.compiling && creating == p_other.creating &&
				font.chinese == p_other.font.chinese && font.scale == p_other.font.scale &&
				seconds == p_other.seconds && dpi == p_other.dpi;
	}
};

DisplayState displayed{};

struct WindowStart {
	HWND game;
	HANDLE ready;
	std::atomic<bool> created{ false };
};

uint64_t qpc_now() {
	LARGE_INTEGER timestamp;
	QueryPerformanceCounter(&timestamp);
	return timestamp.QuadPart;
}

void store_max(std::atomic<uint64_t> &p_destination, uint64_t p_timestamp) {
	uint64_t previous = p_destination.load(std::memory_order_relaxed);
	while (p_timestamp > previous && !p_destination.compare_exchange_weak(previous, p_timestamp, std::memory_order_relaxed)) {}
}

std::atomic<unsigned> &counter(Activity p_activity) {
	return p_activity == Activity::Shader ? shaders : pipelines;
}

const wchar_t *status_text(const DisplayState &p_state) {
	if (p_state.compiling && p_state.creating) {
		return p_state.font.chinese ? L"正在编译着色器与创建图形管线" : L"Compiling shaders and creating pipelines";
	}
	if (p_state.compiling) return p_state.font.chinese ? L"正在编译着色器" : L"Compiling shaders";
	if (p_state.creating) return p_state.font.chinese ? L"正在创建图形管线" : L"Creating graphics pipelines";
	return p_state.font.chinese ? L"当前未在编译着色器" : L"No shader compilation running";
}

int pixels(int p_size, const DisplayState &p_state) {
	return MulDiv(p_size, p_state.dpi * p_state.font.scale, USER_DEFAULT_SCREEN_DPI * 100);
}

void paint(HWND p_window) {
	PAINTSTRUCT paint_state;
	HDC dc = BeginPaint(p_window, &paint_state);
	RECT bounds;
	GetClientRect(p_window, &bounds);
	HBRUSH fill = CreateSolidBrush(RGB(12, 20, 25));
	FillRect(dc, &bounds, fill);
	DeleteObject(fill);
	HFONT font = CreateFontW(-pixels(title_size, displayed), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
			DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH,
			displayed.font.chinese ? L"Microsoft YaHei UI" : L"Segoe UI");
	HGDIOBJ old_font = SelectObject(dc, font);
	SetBkMode(dc, TRANSPARENT);
	SetTextColor(dc, RGB(235, 234, 222));
	bounds.left += pixels(margin, displayed);
	bounds.right -= pixels(margin, displayed);
	wchar_t elapsed[32];
	std::swprintf(elapsed, 32, L"%02llu:%02llu", displayed.seconds / 60, displayed.seconds % 60);
	DrawTextW(dc, elapsed, -1, &bounds, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
	bounds.right -= pixels(67, displayed);
	const wchar_t *label = status_text(displayed);
	DrawTextW(dc, label, -1, &bounds, DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX);
	SelectObject(dc, old_font);
	DeleteObject(font);
	EndPaint(p_window, &paint_state);
	wchar_t title[128];
	std::swprintf(title, 128, L"%ls  %ls", label, elapsed);
	SetWindowTextW(p_window, title);
}

LRESULT CALLBACK window_proc(HWND p_window, UINT p_message, WPARAM p_wparam, LPARAM p_lparam) {
	if (p_message == WM_PAINT) {
		paint(p_window);
		return 0;
	}
	return DefWindowProcW(p_window, p_message, p_wparam, p_lparam);
}

bool visible(HWND p_game) {
	HWND foreground = GetForegroundWindow();
	return (!foreground || foreground == p_game) && IsWindowVisible(p_game) && !IsIconic(p_game);
}

void update_window(HWND p_bar, HWND p_game, RECT &r_last, bool &r_shown) {
	if (!visible(p_game)) {
		if (r_shown) ShowWindow(p_bar, SW_HIDE);
		r_shown = false;
		return;
	}
	DisplayState next{ shaders.load() != 0, pipelines.load() != 0, appearance.load(),
		(GetTickCount64() - started_at) / 1000, GetDpiForWindow(p_game) };
	RECT client;
	POINT origin{};
	if (!GetClientRect(p_game, &client) || !ClientToScreen(p_game, &origin)) return;
	RECT bounds{ origin.x, origin.y + std::max(0L, client.bottom - pixels(base_height, next)),
		origin.x + client.right, origin.y + client.bottom };
	if (!r_shown || !EqualRect(&bounds, &r_last)) {
		SetWindowPos(p_bar, HWND_TOPMOST, bounds.left, bounds.top, bounds.right - bounds.left,
				bounds.bottom - bounds.top, SWP_NOACTIVATE | SWP_SHOWWINDOW);
		r_last = bounds;
		r_shown = true;
	}
	if (!(displayed == next)) {
		displayed = next;
		InvalidateRect(p_bar, nullptr, FALSE);
	}
}

HWND make_window() {
	WNDCLASSW window_spec{};
	window_spec.lpfnWndProc = window_proc;
	window_spec.hInstance = GetModuleHandleW(nullptr);
	window_spec.lpszClassName = window_class;
	if (!RegisterClassW(&window_spec) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS) return nullptr;
	HWND bar = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT,
			window_class, L"Watcher startup", WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, window_spec.hInstance, nullptr);
	if (bar && !SetLayeredWindowAttributes(bar, 0, 255, LWA_ALPHA)) {
		DestroyWindow(bar);
		return nullptr;
	}
	return bar;
}

DWORD WINAPI draw_status(void *p_game) {
	WindowStart &request = *static_cast<WindowStart *>(p_game);
	HWND game = request.game;
	SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
	HWND bar = make_window();
	request.created.store(bar != nullptr);
	SetEvent(request.ready);
	if (!bar) return GetLastError();
	RECT last_bounds{};
	bool shown = false;
	while (WaitForSingleObject(stop_event, 0) == WAIT_TIMEOUT && IsWindow(game)) {
		MSG message;
		while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) DispatchMessageW(&message);
		update_window(bar, game, last_bounds, shown);
		MsgWaitForMultipleObjects(1, &stop_event, FALSE, refresh_ms, QS_ALLINPUT);
	}
	DestroyWindow(bar);
	return 0;
}

} // namespace

bool start(void *p_game_window, bool p_audit) {
	stop_event = CreateEventW(nullptr, TRUE, FALSE, nullptr);
	if (!stop_event) return false;
	WindowStart request{ static_cast<HWND>(p_game_window), CreateEventW(nullptr, TRUE, FALSE, nullptr) };
	if (!request.ready) { stop(); return false; }
	started_at = GetTickCount64();
	appearance.store({ PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE, 100 });
	required_ready.store(0);
	audit_requested = p_audit;
	audit.store(p_audit);
	running.store(true);
	window_thread = CreateThread(nullptr, 0, draw_status, &request, 0, nullptr);
	if (window_thread) WaitForSingleObject(request.ready, INFINITE);
	CloseHandle(request.ready);
	if (!request.created.load()) stop();
	return request.created.load();
}

void stop() {
	running.store(false);
	audit.store(false);
	if (!stop_event) return;
	SetEvent(stop_event);
	if (window_thread) {
		WaitForSingleObject(window_thread, INFINITE);
		CloseHandle(window_thread);
		window_thread = nullptr;
	}
	CloseHandle(stop_event);
	stop_event = nullptr;
}

bool is_auditing() { return audit.load(std::memory_order_relaxed); }

void require(uint64_t p_call_end) {
	if (p_call_end && is_auditing()) store_max(current_work ? current_work->last_call : required_ready, p_call_end);
}

void require(const WorkTiming &p_work) {
	if (is_auditing()) require(p_work.last_call.load(std::memory_order_relaxed));
}

WorkScope::WorkScope(WorkTiming &p_work) : previous(current_work), tracking(is_auditing()) {
	if (tracking) current_work = &p_work;
}

WorkScope::~WorkScope() {
	if (tracking) current_work = previous;
}

Call::Call(Activity p_activity) : activity(p_activity), active(running.load(std::memory_order_relaxed)) {
	if (active) ++counter(activity);
}

Call::~Call() { finish(); }

uint64_t Call::finish() {
	if (!active) return 0;
	active = false;
	const uint64_t finished_at = is_auditing() ? qpc_now() : 0;
	require(finished_at);
	--counter(activity);
	return finished_at;
}

} // namespace WatcherStartup

extern "C" __declspec(dllexport) void watcher_startup_set_appearance(int p_chinese, int p_text_scale) {
	WatcherStartup::appearance.store({ p_chinese != 0, p_text_scale });
}

extern "C" __declspec(dllexport) void watcher_startup_finish() { WatcherStartup::stop(); }

extern "C" __declspec(dllexport) int64_t watcher_startup_required_ready_qpc() {
	return WatcherStartup::audit_requested ? int64_t(WatcherStartup::required_ready.load()) : -1;
}
