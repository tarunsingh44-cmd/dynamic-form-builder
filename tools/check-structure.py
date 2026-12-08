"""
Catches a method declared INSIDE another method.

That mistake balances perfectly, so a brace counter says nothing, and this sandbox
cannot compile Infrastructure to find out. It reached the user once; this exists so
it cannot again.

The rule: a member with an access modifier is only legal when the brace it sits in
was opened by a TYPE. So the checker keeps a stack of what opened each brace.
"""
import pathlib, re, sys

MEMBER = re.compile(
    r'^\s*(?:\[[^\]]*\]\s*)*'
    r'(?:public|private|protected|internal)\s+'
    r'(?:static\s+|async\s+|override\s+|virtual\s+|sealed\s+|abstract\s+|readonly\s+|partial\s+|new\s+|const\s+|extern\s+|unsafe\s+|required\s+|volatile\s+)*'
    r'[\w<>\[\],\?\.\s]+\s+\w+\s*[\(\{=;]'
)

TYPE = re.compile(
    r'^\s*(?:\[[^\]]*\]\s*)*'
    r'(?:(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|file|record|ref)\s+)*'
    r'(?:class|interface|struct|record|enum)\b'
)

def strip(src):
    out, i, n = [], 0, len(src)
    while i < n:
        if src.startswith('//', i):
            j = src.find('\n', i); i = n if j < 0 else j; continue
        if src.startswith('/*', i):
            j = src.find('*/', i + 2)
            out.append('\n' * src[i:(n if j < 0 else j + 2)].count('\n'))
            i = n if j < 0 else j + 2; continue
        if src.startswith('@"', i):
            j = i + 2
            while j < n:
                if src[j] == '"' and not (j + 1 < n and src[j + 1] == '"'): break
                if src[j] == '"': j += 2; continue
                j += 1
            out.append('""'); i = j + 1; continue
        if src[i] == '"':
            j = i + 1
            while j < n and src[j] != '"':
                if src[j] == '\\': j += 1
                j += 1
            out.append('""'); i = j + 1; continue
        if src[i] == "'":
            j = i + 1
            while j < n and src[j] != "'":
                if src[j] == '\\': j += 1
                j += 1
            out.append("''"); i = j + 1; continue
        out.append(src[i]); i += 1
    return ''.join(out)

problems = []

for path in sorted(pathlib.Path('src').rglob('*.cs')):
    if '/obj/' in str(path) or '/bin/' in str(path):
        continue

    # stack[-1] is True when the innermost open brace was opened by a type.
    stack = [True]          # file level: a type may be declared
    pending_type = False

    for number, line in enumerate(strip(path.read_text()).split('\n'), start=1):
        if MEMBER.match(line) and not TYPE.match(line) and not stack[-1]:
            problems.append(
                f'{path}:{number}: member declared inside a method body\n'
                f'    {line.strip()[:90]}')

        if TYPE.match(line):
            pending_type = True

        for char in line:
            if char == '{':
                stack.append(pending_type)
                pending_type = False
            elif char == '}':
                if len(stack) > 1:
                    stack.pop()

        if line.rstrip().endswith(';'):
            pending_type = False

for problem in problems:
    print(problem)

print(f'{len(problems)} suspicious member(s)')
sys.exit(1 if problems else 0)
