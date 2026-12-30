"""Riscrive le prove comuni con i percorsi del Mac: python3 strumenti/prove-mac.py da a

Le prove di tests/Moosek.Tests usano percorsi di Windows inventati. Qui C:\\Musica\\a.mp3 diventa /C/Musica/a.mp3,
soltanto dentro le stringhe. Lo chiama tests/Moosek.Mac.Tests prima di compilare; gli originali non cambiano.
"""
import pathlib
import re
import sys

# Salta i commenti; poi stringhe letterali (@"..." e $@"..."), normali ("...") e caratteri ('\\\\').
PIECES = re.compile(r'''//[^\n]*|(?:\$@|@\$|@)"(?:[^"]|"")*"|\$?"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)+\'''')


def disk(text):
    text = re.sub(r'file:///([A-Z]):/', r'file:///\1/', text)
    return re.sub(r'(?:(?<![A-Za-z0-9])|(?<=\\[rnt]))([A-Za-z]):(?=/)', r'/\1', text)


def piece(match, json):
    text = match[0]
    if text.startswith('//') or json and ('""' in text or not text.lstrip('$').startswith('@')):
        return text
    if text.startswith('"') or text.startswith('$"') or text.startswith("'"):
        return disk(text.replace('\\\\', '/'))
    return disk(text.replace('\\', '/'))


def main(source, target):
    target.mkdir(parents=True, exist_ok=True)
    for file in sorted(source.glob('*.cs')):
        json = file.name in ('JsonTests.cs', 'OnlineTests.cs')  # qui \\n e \\u sono dentro un JSON: si toccano solo i percorsi
        text = PIECES.sub(lambda match: piece(match, json), file.read_text(encoding='utf-8'))
        (target / file.name).write_text(text, encoding='utf-8', newline='\n')


if __name__ == '__main__':
    main(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
