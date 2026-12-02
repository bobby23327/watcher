#pragma once

#include <atomic>
#include <cstdint>

namespace WatcherStartup {

enum class Activity : uint8_t { Shader, Pipeline };

struct WorkTiming {
	std::atomic<uint64_t> last_call{ 0 };
};

class WorkScope {
	WorkTiming *previous = nullptr;
	bool tracking = false;

public:
	explicit WorkScope(WorkTiming &p_work);
	~WorkScope();
	WorkScope(const WorkScope &) = delete;
	WorkScope &operator=(const WorkScope &) = delete;
};

class Call {
	Activity activity;
	bool active;

public:
	explicit Call(Activity p_activity);
	~Call();
	uint64_t finish();
	Call(const Call &) = delete;
	Call &operator=(const Call &) = delete;
};

bool start(void *p_game_window, bool p_audit);
void stop();
bool is_auditing();
void require(uint64_t p_call_end);
void require(const WorkTiming &p_work);

} // namespace WatcherStartup
