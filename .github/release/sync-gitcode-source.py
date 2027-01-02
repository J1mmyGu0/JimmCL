import os
import re
import subprocess
import sys


DESTINATION = 'https://gitcode.com/J1mmyGu0/JimmCL.git'
MAIN = 'refs/heads/main'
SOURCE_BRANCHES = (MAIN, 'refs/heads/jimmcl-legacy')
GITCODE_HELPER = (
    '!f() { if [ "$1" = get ]; then '
    'printf "username=J1mmyGu0\\npassword=%s\\n" "$GITCODE_TOKEN"; fi; }; f'
)


class SyncError(Exception):
    pass


def git(*args, publish=False):
    env = dict(os.environ, GIT_TERMINAL_PROMPT='0')
    token = env.pop('GITCODE_TOKEN', '')
    options = ['-c', 'credential.helper=', '-c', 'http.followRedirects=false']
    if publish:
        if not token:
            raise SyncError('GitCode source sync requires the existing GITCODE_TOKEN secret.')
        env['GITCODE_TOKEN'] = token
        options += ['-c', 'credential.useHttpPath=true',
                    '-c', f'credential.{DESTINATION}.helper={GITCODE_HELPER}']

    result = subprocess.run(['git', *options, *args], env=env, capture_output=True,
                            text=True, timeout=360)
    if result.returncode:
        raise SyncError(f'GitCode source sync failed during git {args[0]}.')
    return result.stdout.strip()


def refs(text):
    return {ref: commit for commit, ref in (line.split() for line in text.splitlines())}


def synchronize(expected_main):
    if (not re.fullmatch(r'[0-9a-f]{40}', expected_main)
            or git('rev-parse', 'HEAD') != expected_main
            or refs(git('ls-remote', '--refs', 'origin', MAIN)).get(MAIN) != expected_main):
        raise SyncError('The requested SHA is no longer the GitHub main checkout and tip.')

    source_refs = refs(git('for-each-ref', '--format=%(objectname) %(refname)', 'refs/tags'))
    source_refs[MAIN] = expected_main
    for branch in SOURCE_BRANCHES[1:]:
        tracking_branch = branch.replace('refs/heads/', 'refs/remotes/origin/', 1)
        source_refs[branch] = git('rev-parse', '--verify', tracking_branch)

    before = refs(git('ls-remote', '--refs', '--heads', '--tags', DESTINATION))
    if MAIN not in before:
        raise SyncError('The existing GitCode main branch could not be found.')

    pending = {}
    for ref, commit in sorted(source_refs.items()):
        previous = before.get(ref)
        if previous == commit:
            continue
        if previous and ref.startswith('refs/tags/'):
            print(f'Preserved GitCode tag {ref.removeprefix("refs/tags/")} ({previous}).')
            continue
        if previous:
            try:
                git('merge-base', '--is-ancestor', previous, commit)
            except SyncError:
                raise SyncError(f'GitCode {ref} is not an ancestor of GitHub {ref}.') from None
        pending[ref] = commit

    if pending:
        refspecs = [f'{commit}:{ref}' for ref, commit in pending.items()]
        git('push', '--atomic', DESTINATION, *refspecs, publish=True)

    after = refs(git('ls-remote', '--refs', '--heads', '--tags', DESTINATION))
    expected = before | pending
    if any(after.get(ref) != commit for ref, commit in expected.items()):
        raise SyncError('GitCode source verification failed after push.')

    for ref in SOURCE_BRANCHES:
        print(f'Verified GitCode {ref} at {after[ref]}.')
    print(f'Updated {len(pending)} GitCode refs. Verified {len(before.keys() - pending.keys())} unchanged refs.')


if __name__ == '__main__':
    try:
        if (os.environ.get('GITHUB_REPOSITORY_ID') != '1495679693'
                or os.environ.get('GITHUB_REF') != MAIN
                or os.environ.get('GITHUB_EVENT_NAME') != 'workflow_dispatch'):
            raise SyncError('Run the source mirroring workflow manually on JimmCL main.')
        synchronize(os.environ.get('EXPECTED_SOURCE_COMMIT', ''))
    except SyncError as error:
        print(f'::error::{error}', file=sys.stderr)
        sys.exit(1)
    except subprocess.TimeoutExpired:
        print('::error::GitCode source sync exceeded the Git command timeout.', file=sys.stderr)
        sys.exit(1)
