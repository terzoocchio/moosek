# Tiene occupati i processori per un po', poi finisce da solo: Moosek e le prove devono reggere anche un computer pieno.
# uso: python strumenti/carico.py <quanti> <secondi>
import multiprocessing, sys, time

def spin(until):
    while time.time() < until:
        for _ in range(100000): pass

if __name__ == '__main__':
    end = time.time() + float(sys.argv[2])
    busy = [multiprocessing.Process(target=spin, args=(end,)) for _ in range(int(sys.argv[1]))]
    for process in busy: process.start()
    for process in busy: process.join()
