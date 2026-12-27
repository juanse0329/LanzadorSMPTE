// Una tarjeta ASIO de mentira, para probar en GitHub cómo CueLine abre y atiende una tarjeta de muchos canales.
// No es SoundGrid: imita sus canales, su ritmo y lo que pasa cuando el programa contesta tarde.
// Entrega el SMPTE de C:\asiofalso\ltc.raw en la entrada 1 y anota lo que ve en C:\asiofalso\tarjeta.txt.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <objbase.h>
#include <unknwn.h>
#include <mmsystem.h>
#include <avrt.h>
#include <cstdio>
#include <cstring>
#include <vector>
#pragma comment(lib, "avrt.lib")
#pragma comment(lib, "winmm.lib")
#pragma comment(lib, "advapi32.lib")

static const GUID CLSID_Falso = {0x7a1f3c52,0x90ab,0x4d1e,{0x8c,0x11,0x5e,0x2d,0x6b,0x7f,0x00,0x01}};
static HINSTANCE yo; static long objetos = 0;
const int ENTRADAS = 128, SALIDAS = 128, BLOQUE = 128; const double SR = 48000;

#pragma pack(push, 4)
struct Info { long entrada, canal; void* b[2]; };
struct Canal { long canal, entrada, activo, grupo, tipo; char nombre[32]; };
struct Avisos { void (*cambio)(long, long); void (*frecuencia)(double); long (*mensaje)(long, long, void*, double*); void* (*cambioT)(void*, long, long); };
#pragma pack(pop)

struct IAsio : IUnknown {
  virtual long init(void*) = 0; virtual void getDriverName(char*) = 0; virtual long getDriverVersion() = 0; virtual void getErrorMessage(char*) = 0;
  virtual long start() = 0; virtual long stop() = 0; virtual long getChannels(long*, long*) = 0; virtual long getLatencies(long*, long*) = 0;
  virtual long getBufferSize(long*, long*, long*, long*) = 0; virtual long canSampleRate(double) = 0; virtual long getSampleRate(double*) = 0; virtual long setSampleRate(double) = 0;
  virtual long getClockSources(void*, long*) = 0; virtual long setClockSource(long) = 0; virtual long getSamplePosition(void*, void*) = 0; virtual long getChannelInfo(Canal*) = 0;
  virtual long createBuffers(Info*, long, long, Avisos*) = 0; virtual long disposeBuffers() = 0; virtual long controlPanel() = 0; virtual long future(long, void*) = 0; virtual long outputReady() = 0;
};

static void Anotar(const char* f, ...) {
  char t[400]; va_list a; va_start(a, f); vsnprintf(t, sizeof t, f, a); va_end(a);
  FILE* s = nullptr; if (!fopen_s(&s, "C:\\asiofalso\\tarjeta.txt", "a")) { fprintf(s, "%s\n", t); fclose(s); }
}

class Falso : public IAsio {
  long refs = 1; std::vector<std::vector<int>> mem; int* e1[2] = {}; Avisos av = {}; HANDLE hilo = nullptr; volatile bool fin = false;
  int nE = 0, nS = 0;
public:
  Falso() { InterlockedIncrement(&objetos); }
  HRESULT __stdcall QueryInterface(REFIID, void** p) override { *p = this; AddRef(); return S_OK; }
  ULONG __stdcall AddRef() override { return InterlockedIncrement(&refs); }
  ULONG __stdcall Release() override { long n = InterlockedDecrement(&refs); if (!n) { stop(); InterlockedDecrement(&objetos); delete this; } return n; }
  long init(void*) override { return 1; }
  void getDriverName(char* n) override { strcpy_s(n, 32, "Tarjeta de mentira"); }
  long getDriverVersion() override { return 1; }
  void getErrorMessage(char* n) override { strcpy_s(n, 32, "sin error"); }
  long getChannels(long* a, long* b) override { *a = ENTRADAS; *b = SALIDAS; return 0; }
  long getLatencies(long* a, long* b) override { *a = *b = BLOQUE; return 0; }
  long getBufferSize(long* a, long* b, long* c, long* d) override { *a = *b = *c = BLOQUE; *d = 0; return 0; }
  long canSampleRate(double r) override { return r == SR ? 0 : -995; }
  long getSampleRate(double* r) override { *r = SR; return 0; }
  long setSampleRate(double r) override { Anotar("CAMBIO DE FRECUENCIA PEDIDO: %f", r); return 0; }
  long getClockSources(void*, long* n) override { *n = 0; return 0; }
  long setClockSource(long) override { return 0; }
  long getSamplePosition(void*, void*) override { return 0; }
  long getChannelInfo(Canal* c) override { c->activo = 0; c->grupo = 0; c->tipo = 18; sprintf_s(c->nombre, "Canal %ld", c->canal + 1); return 0; }
  long createBuffers(Info* i, long n, long m, Avisos* a) override {
    if (m != BLOQUE) return -997;
    av = *a; nE = nS = 0; mem.clear(); mem.reserve(n * 2);
    for (long k = 0; k < n; k++) for (int b = 0; b < 2; b++) {
      mem.emplace_back(BLOQUE, 0); i[k].b[b] = mem.back().data();
      if (i[k].entrada && i[k].canal == 0) e1[b] = mem.back().data();
      if (b) continue; if (i[k].entrada) nE++; else nS++;
    }
    Anotar("abiertos: %d de %d entradas y %d de %d salidas", nE, ENTRADAS, nS, SALIDAS); return 0;
  }
  long disposeBuffers() override { stop(); mem.clear(); return 0; }
  long controlPanel() override { return 0; }
  long future(long, void*) override { return -1000; }
  long outputReady() override { return -1000; }
  long start() override { fin = false; hilo = CreateThread(nullptr, 0, [](void* y) -> DWORD { ((Falso*)y)->Correr(); return 0; }, this, 0, nullptr); return 0; }
  long stop() override { if (hilo) { fin = true; WaitForSingleObject(hilo, 5000); CloseHandle(hilo); hilo = nullptr; } return 0; }

  void Correr() {
    std::vector<int> ltc; FILE* s = nullptr;
    if (!fopen_s(&s, "C:\\asiofalso\\ltc.raw", "rb")) { fseek(s, 0, SEEK_END); ltc.resize(ftell(s) / 4); fseek(s, 0, SEEK_SET); fread(ltc.data(), 4, ltc.size(), s); fclose(s); }
    bool perder = GetFileAttributesA("C:\\asiofalso\\perder.txt") != INVALID_FILE_ATTRIBUTES;
    DWORD t = 0; AvSetMmThreadCharacteristicsW(L"Pro Audio", &t); timeBeginPeriod(1);
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_TIME_CRITICAL);
    LARGE_INTEGER f, z, a, b; QueryPerformanceFrequency(&f); QueryPerformanceCounter(&z);
    const double paso = BLOQUE / SR * f.QuadPart; long long n = 0, perdidos = 0, propios = 0, tardias = 0, entregas = 0; double mayor = 0; int cual = 0;
    while (!fin) {
      n++;
      do { QueryPerformanceCounter(&a); double falta = (z.QuadPart + n * paso - a.QuadPart) * 1000.0 / f.QuadPart; if (falta > 2) Sleep(1); else YieldProcessor(); } while (a.QuadPart < z.QuadPart + n * paso);
      // retrasos de la propia máquina de pruebas, que no son culpa del programa
      long long yo_ = (long long)((a.QuadPart - z.QuadPart) / paso) - n; if (yo_ > 0) { propios += yo_; n += yo_; }
      // a propósito: un bloque cada 4 segundos que la tarjeta no entrega
      if (perder && n % 1500 == 1499) continue;
      for (int k = 0; k < BLOQUE; k++) { size_t p = (size_t)(n * BLOQUE + k); if (e1[cual]) e1[cual][k] = p < ltc.size() ? ltc[p] : 0; }
      QueryPerformanceCounter(&a); av.cambio(cual, 0); QueryPerformanceCounter(&b);
      double ms = (b.QuadPart - a.QuadPart) * 1000.0 / f.QuadPart; if (ms > mayor) mayor = ms; entregas++; cual ^= 1;
      // si contestó cuando ya tocaba el bloque siguiente, una tarjeta real pierde ese audio
      long long v = (long long)((b.QuadPart - z.QuadPart) / paso) - n; if (v > 0) { perdidos += v; n += v; tardias++; }
    }
    timeEndPeriod(1);
    Anotar("cerrada: %lld entregas, el programa contesto tarde %lld veces y se perdieron %lld bloques; la mayor demora fue de %.2f ms; retrasos propios de la maquina: %lld", entregas, tardias, perdidos, mayor, propios);
  }
};

struct Fabrica : IClassFactory {
  HRESULT __stdcall QueryInterface(REFIID, void** p) override { *p = this; return S_OK; }
  ULONG __stdcall AddRef() override { return 2; }
  ULONG __stdcall Release() override { return 1; }
  HRESULT __stdcall CreateInstance(IUnknown*, REFIID, void** p) override { *p = static_cast<IAsio*>(new Falso()); return S_OK; }
  HRESULT __stdcall LockServer(BOOL) override { return S_OK; }
} fabrica;

BOOL WINAPI DllMain(HINSTANCE h, DWORD r, void*) { if (r == DLL_PROCESS_ATTACH) yo = h; return TRUE; }
extern "C" HRESULT __stdcall DllGetClassObject(REFCLSID, REFIID, void** p) { *p = &fabrica; return S_OK; }
extern "C" HRESULT __stdcall DllCanUnloadNow() { return S_FALSE; }
