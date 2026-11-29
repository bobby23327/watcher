#include <windows.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <mmdeviceapi.h>
#include <wrl.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <memory>
#include <sstream>
#include <stdexcept>
#include <vector>

namespace {
using Microsoft::WRL::ComPtr;
using Handle = std::unique_ptr<void, decltype(&CloseHandle)>;

constexpr int sample_rate = 48000;
constexpr int channels = 2;
constexpr int tone_period = 64;
constexpr int analysis_frames = 512;
constexpr int minimum_tone_frames = 4 * sample_rate;
constexpr double minimum_pcm_rms = 30;
constexpr double minimum_tone_energy_fraction = 0.97;
constexpr double full_circle = 6.283185307179586;

void require_success(HRESULT result, const char *operation) {
    if (FAILED(result)) {
        std::ostringstream message;
        message << operation << " failed with HRESULT 0x" << std::hex << static_cast<uint32_t>(result);
        throw std::runtime_error(message.str());
    }
}

Handle require_handle(HANDLE handle, const char *operation) {
    if (!handle) {
        require_success(HRESULT_FROM_WIN32(GetLastError()), operation);
    }
    return Handle(handle, CloseHandle);
}

Handle create_event() {
    return require_handle(CreateEventW(nullptr, FALSE, FALSE, nullptr), "Create audio event");
}

class LoopbackActivation final : public Microsoft::WRL::RuntimeClass<
        Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>,
        IActivateAudioInterfaceCompletionHandler, Microsoft::WRL::FtmBase> {
public:
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation *operation) override {
        HRESULT activation = E_UNEXPECTED;
        ComPtr<IUnknown> result;
        status = operation->GetActivateResult(&activation, &result);
        if (SUCCEEDED(status)) {
            status = FAILED(activation) ? activation : result.As(&client);
        }
        if (!SetEvent(completed.get())) {
            return HRESULT_FROM_WIN32(GetLastError());
        }
        return S_OK;
    }

    Handle completed = create_event();
    ComPtr<IAudioClient> client;
    HRESULT status = E_UNEXPECTED;
};

ComPtr<IAudioClient> activate(DWORD pid) {
    AUDIOCLIENT_ACTIVATION_PARAMS process{};
    process.ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
    process.ProcessLoopbackParams.TargetProcessId = pid;
    process.ProcessLoopbackParams.ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
    PROPVARIANT parameters{};
    parameters.vt = VT_BLOB;
    parameters.blob.cbSize = sizeof(process);
    parameters.blob.pBlobData = reinterpret_cast<BYTE *>(&process);
    auto completion = Microsoft::WRL::Make<LoopbackActivation>();
    ComPtr<IActivateAudioInterfaceAsyncOperation> operation;
    require_success(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,
                            __uuidof(IAudioClient), &parameters, completion.Get(), &operation),
            "Request WASAPI process loopback");
    if (WaitForSingleObject(completion->completed.get(), 3000) != WAIT_OBJECT_0) {
        throw std::runtime_error("Timed out activating WASAPI process loopback.");
    }
    require_success(completion->status, "Activate WASAPI process loopback");
    return completion->client;
}

constexpr WAVEFORMATEX format{
    WAVE_FORMAT_PCM, channels, sample_rate, sample_rate * channels * sizeof(int16_t),
    channels * sizeof(int16_t), 8 * sizeof(int16_t), 0};

struct Recording {
    std::vector<int16_t> pcm;
    unsigned discontinuities = 0;
};

void drain(IAudioCaptureClient &capture, Recording &target) {
    UINT32 pending = 0;
    require_success(capture.GetNextPacketSize(&pending), "Read WASAPI packet size");
    while (pending > 0) {
        BYTE *data = nullptr;
        UINT32 frames = 0;
        DWORD flags = 0;
        require_success(capture.GetBuffer(&data, &frames, &flags, nullptr, nullptr), "Read WASAPI packet");
        const size_t offset = target.pcm.size();
        target.pcm.resize(offset + frames * channels);
        if (!(flags & AUDCLNT_BUFFERFLAGS_SILENT)) {
            std::memcpy(target.pcm.data() + offset, data, frames * channels * sizeof(int16_t));
        }
        if (flags & AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY) {
            target.discontinuities++;
        }
        require_success(capture.ReleaseBuffer(frames), "Release WASAPI packet");
        require_success(capture.GetNextPacketSize(&pending), "Read WASAPI packet size");
    }
}

Recording record(IAudioClient &client, HANDLE probe) {
    constexpr DWORD flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK |
            AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    const auto ready = create_event();
    require_success(client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 0, 0, &format, nullptr),
            "Initialize 48 kHz WASAPI capture");
    require_success(client.SetEventHandle(ready.get()), "Set WASAPI capture event");
    ComPtr<IAudioCaptureClient> capture;
    require_success(client.GetService(IID_PPV_ARGS(&capture)), "Get WASAPI capture service");
    Recording recording;
    recording.pcm.reserve(10 * sample_rate * channels);
    require_success(client.Start(), "Start WASAPI capture");
    const HANDLE sources[] = {probe, ready.get()};
    const auto expires = std::chrono::steady_clock::now() + std::chrono::seconds(15);
    while (std::chrono::steady_clock::now() < expires) {
        const DWORD signaled = WaitForMultipleObjects(2, sources, FALSE, 1000);
        if (signaled == WAIT_OBJECT_0) {
            require_success(client.Stop(), "Stop WASAPI capture");
            return recording;
        }
        if (signaled != WAIT_OBJECT_0 + 1) {
            throw std::runtime_error("The WASAPI capture event stopped advancing.");
        }
        drain(*capture.Get(), recording);
    }
    throw std::runtime_error("The exported probe did not exit within the capture deadline.");
}

struct WaveHeader {
    char riff[4] = {'R', 'I', 'F', 'F'};
    uint32_t riff_size = 0;
    char wave[4] = {'W', 'A', 'V', 'E'};
    char fmt[4] = {'f', 'm', 't', ' '};
    uint32_t format_size = 16;
    uint16_t format_tag = format.wFormatTag;
    uint16_t channel_count = format.nChannels;
    uint32_t frames_per_second = format.nSamplesPerSec;
    uint32_t bytes_per_second = format.nAvgBytesPerSec;
    uint16_t block_size = format.nBlockAlign;
    uint16_t bits_per_sample = format.wBitsPerSample;
    char data[4] = {'d', 'a', 't', 'a'};
    uint32_t data_size = 0;
};

void write_wav(const std::filesystem::path &path, const Recording &recording) {
    static_assert(sizeof(WaveHeader) == 44);
    WaveHeader header;
    header.data_size = static_cast<uint32_t>(recording.pcm.size() * sizeof(int16_t));
    header.riff_size = header.data_size + sizeof(WaveHeader) - 8;
    std::ofstream output(path, std::ios::binary);
    output.exceptions(std::ios::failbit | std::ios::badbit);
    output.write(reinterpret_cast<const char *>(&header), sizeof(header));
    output.write(reinterpret_cast<const char *>(recording.pcm.data()), header.data_size);
    output.close();
}

bool has_tone(const int16_t *samples, size_t channel) {
    double energy = 0;
    double cosine = 0;
    double sine = 0;
    for (int i = 0; i < analysis_frames; ++i) {
        const double sample = samples[i * channels + channel];
        const double angle = full_circle * (i % tone_period) / tone_period;
        energy += sample * sample;
        cosine += sample * std::cos(angle);
        sine += sample * std::sin(angle);
    }
    constexpr double minimum_energy = analysis_frames * minimum_pcm_rms * minimum_pcm_rms;
    const double tone_energy = 2 * (cosine * cosine + sine * sine) / analysis_frames;
    return energy >= minimum_energy && tone_energy >= minimum_tone_energy_fraction * energy;
}

size_t longest_tone(const Recording &recording) {
    size_t longest = 0;
    size_t current = 0;
    constexpr size_t window = analysis_frames * channels;
    for (size_t i = 0; i + window <= recording.pcm.size(); i += window) {
        const int16_t *start = recording.pcm.data() + i;
        current = has_tone(start, 0) && has_tone(start, 1) ? current + analysis_frames : 0;
        longest = std::max(longest, current);
    }
    return longest;
}

struct ComApartment {
    ComApartment() { require_success(CoInitializeEx(nullptr, COINIT_MULTITHREADED), "Initialize COM"); }
    ~ComApartment() { CoUninitialize(); }
};
} // namespace

int wmain(int argc, wchar_t **argv) {
    try {
        if (argc != 3) {
            throw std::invalid_argument("Usage: wasapi_loopback <probe pid> <wave output path>");
        }
        const ComApartment apartment;
        const DWORD pid = std::stoul(argv[1]);
        const auto probe = require_handle(OpenProcess(SYNCHRONIZE, FALSE, pid), "Open probe process");
        const auto client = activate(pid);
        const Recording recording = record(*client.Get(), probe.get());
        write_wav(argv[2], recording);
        const size_t continuous = longest_tone(recording);
        const bool verified = continuous >= minimum_tone_frames && recording.discontinuities == 0;
        std::cout << "{\"mix_rate\":" << sample_rate << ",\"target_pid\":" << pid
                  << ",\"pcm_frames\":" << recording.pcm.size() / channels
                  << ",\"continuous_tone_frames\":" << continuous
                  << ",\"discontinuities\":" << recording.discontinuities
                  << ",\"verified\":" << (verified ? "true" : "false") << "}\n";
        return verified ? 0 : 1;
    } catch (const std::exception &error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
