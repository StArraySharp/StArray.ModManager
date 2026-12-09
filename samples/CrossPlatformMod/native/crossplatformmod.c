#ifdef _WIN32
#define CROSSPLATFORMMOD_EXPORT __declspec(dllexport)
#else
#define CROSSPLATFORMMOD_EXPORT __attribute__((visibility("default")))
#endif

CROSSPLATFORMMOD_EXPORT int crossplatformmod_add(int left, int right)
{
    return left + right;
}
