// Keep the bundle entry point native when signing on macOS. Replace this
// process twice (shell, then apphost) so Launch Services keeps the same PID.
#include <limits.h>
#include <mach-o/dyld.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

int main(int argc, char **argv) {
    char path[PATH_MAX], script[PATH_MAX];
    uint32_t size = sizeof path;
    if (_NSGetExecutablePath(path, &size) != 0 || !realpath(path, script)) return 1;
    char *name = strrchr(script, '/');
    const char suffix[] = "/../Resources/unix-runtime.sh";
    if (!name || (size_t)(name - script) + sizeof suffix > sizeof script) return 1;
    memcpy(name, suffix, sizeof suffix);
    char **args = calloc((size_t)argc + 2, sizeof *args);
    if (!args) return 1;
    args[0] = "/bin/sh";
    args[1] = script;
    for (int i = 1; i < argc; ++i) args[i + 1] = argv[i];
    execv(args[0], args);
    perror("JimmCL");
    return 1;
}
