#include <EGL/egl.h>

// Keep a patchable entry that is called only by this sample.
__attribute__((visibility("default"), noinline))
EGLBoolean sample_eglSwapBuffers(EGLDisplay display, EGLSurface surface)
{
    return eglSwapBuffers(display, surface);
}
