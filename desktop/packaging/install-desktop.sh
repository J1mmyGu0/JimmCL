#!/bin/sh
# Run once after extracting the archive to its final directory, without sudo.
set -eu
here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
applications="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$applications"
target="$applications/io.github.j1mmygu0.jimmcl.desktop"
temporary=$(mktemp "$applications/.jimmcl.XXXXXXXX")
trap 'rm -f -- "$temporary"' EXIT
chmod u+x "$here/JimmCL"
if [ -f "$here/JimmCL.native" ] && [ ! -L "$here/JimmCL.native" ]; then
    chmod u+x "$here/JimmCL.native"
fi
case "$here" in
    *'
'*) echo "Use a directory without a newline in its name." >&2; exit 1 ;;
esac
# The desktop spec requires escaping both field codes and the quoted command path.
executable=$(printf '%s' "$here/JimmCL" | sed 's/\\/\\\\\\\\/g; s/["$`]/\\\\&/g; s/%/%%/g')
icon=$(printf '%s' "$here/JimmCL.png" | sed 's/\\/\\\\/g')
while IFS= read -r entry || [ -n "$entry" ]; do
    case "$entry" in
        Exec=*) printf 'Exec="%s"\n' "$executable" ;;
        Icon=*) printf 'Icon=%s\n' "$icon" ;;
        *) printf '%s\n' "$entry" ;;
    esac
done < "$here/JimmCL.desktop" > "$temporary"
chmod 644 "$temporary"
mv -f -- "$temporary" "$target"
printf '%s\n' "$target"
