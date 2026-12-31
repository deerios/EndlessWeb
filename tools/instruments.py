#!/usr/bin/env python3
"""
Makes a small file of instruments for the music: those of a large one that the game's songs ask for.

    python3 tools/instruments.py <large.sf2> <folder of the original> <small.sf2>

The large one is FluidR3_GM.sf2, which is free to give away (MIT). Of the game only its songs are read, for their notes. What no song plays is
left out. Sounds in stereo become the left one in the middle, and all but the drums have half as many samples a second.
"""
import struct
import sys
from pathlib import Path

import numpy as np

DRUMS = 128  # their bank
SAMPLE, INSTRUMENT, KEYS, HARDNESS, PAN, QUIETER = 53, 41, 43, 44, 17, 48  # what these numbers of a zone mean
RIGHT = 2  # a kind of sound
BOTH_SIDES = 30  # two sides are this much louder than one, in tenths of a decibel


def asked(folder):
    """What all songs play: for each instrument, as (bank, number), its notes, as (key, how hard)."""
    wanted = {}
    for song in [*folder.glob("mfx/*.mid"), *folder.glob("jbox/*.mid")]:
        file, at = song.read_bytes(), 14
        numbers, notes = {i: {0} for i in range(16)}, {i: set() for i in range(16)}
        while at + 8 <= len(file):
            length = struct.unpack_from(">I", file, at + 4)[0]
            read(file[at + 8:at + 8 + length], numbers, notes)
            at += 8 + length
        # When a channel changes its instrument, each of them gets all notes. That is a bit too much, and never too little.
        for channel in range(16):
            for number in numbers[channel] if notes[channel] else ():
                wanted.setdefault((DRUMS if channel == 9 else 0, number), set()).update(notes[channel])
    return wanted


def read(track, numbers, notes):
    i, status = 0, 0

    def number():
        nonlocal i
        value = 0
        while True:
            byte = track[i]
            i += 1
            value = value << 7 | byte & 127
            if byte < 128:
                return value
    try:
        while i < len(track):
            number()
            if track[i] >= 128:
                status = track[i]
                i += 1
            if status == 0xFF:
                i += 1
                length = number()
                i += length
            elif status in (0xF0, 0xF7):
                length = number()
                i += length
            else:
                if status >> 4 == 0xC:
                    numbers[status & 15].add(track[i])
                elif status >> 4 == 9 and track[i + 1]:
                    notes[status & 15].add((track[i], track[i + 1]))
                i += 1 if status >> 4 in (0xC, 0xD) else 2
    except IndexError:
        pass  # a track that is cut off


def chunks(data):
    at = 0
    while at + 8 <= len(data):
        name, length = struct.unpack_from("<4sI", data, at)
        yield name, data[at + 8:at + 8 + length]
        at += 8 + length + length % 2


def chunk(name, data):
    return name + struct.pack("<I", len(data)) + data + b"\0" * (len(data) % 2)


def records(data, layout):
    return [list(one) for one in struct.iter_unpack(layout, data)]


def halved(wave, loop, after, rate):
    """About half as many samples. What repeats has to stay a whole number of them, or it would be out of tune."""
    around = 64
    length = after - loop
    share = max(1, round(length / 2)) / length if length > 0 else .5
    padded = np.concatenate([np.full(around, wave[0]), wave, np.full(around, wave[-1])]).astype(float)
    # A few more at the end, so that the whole comes out even with the same share as what repeats.
    more = next((i for i in range(4096) if abs((len(padded) + i) * share % 1 - .5) > .499), 0)
    padded = np.concatenate([padded, np.full(more, padded[-1])])
    count = round(len(padded) * share)
    spectrum = np.fft.rfft(padded)[:count // 2 + 1]
    new = np.fft.irfft(spectrum, count) * count / len(padded)
    skip = round(around * share)
    new = np.clip(np.round(new[skip:skip + int(len(wave) * share)]), -32768, 32767).astype("<i2")
    begin = round(loop * share)
    return new, begin, begin + round(length * share), round(rate * share)


def main(large, game, small):
    parts = {data[:4]: dict(chunks(data[4:])) for name, data in chunks(Path(large).read_bytes()[12:])}
    tables, sound = parts[b"pdta"], parts[b"sdta"][b"smpl"]
    presets, instruments = records(tables[b"phdr"], "<20sHHHIII"), records(tables[b"inst"], "<20sH")
    samples = records(tables[b"shdr"], "<20sIIIIIBbHH")
    wanted, new = asked(Path(game)), {}

    def zones(heads, at, bags, generators, modulators, kept, pointer, renumber):
        """Copies the zones that some note needs, of the kept heads with their notes, and gives what they point to new numbers."""
        bag, gen, mod = (records(tables[name], layout) for name, layout in ((bags, "<HH"), (generators, "<HH"), (modulators, "<HHhHH")))
        out = ([], [], [])
        for index, notes in kept:
            first, last = heads[index][at], heads[index + 1][at]
            begin = len(out[0])
            for zone in range(first, last):
                own = gen[bag[zone][0]:bag[zone + 1][0]]
                said = dict(own)
                keys, hardness = (divmod(said.get(kind, 127 << 8), 256) for kind in (KEYS, HARDNESS))
                heard = {(key, hard) for key, hard in notes if keys[1] <= key <= keys[0] and hardness[1] <= hard <= hardness[0]}
                # One without a pointer is for all the others.
                if pointer in said and not heard:
                    continue
                if pointer == SAMPLE and pointer in said and (said.get(PAN) or 0):
                    # The other side is in the same instrument, for the same notes.
                    if samples[said[SAMPLE]][9] & 15 == RIGHT:
                        continue
                    own = [one for one in own if one[0] not in (PAN, QUIETER, SAMPLE)]
                    own += [[QUIETER, max(0, said.get(QUIETER, 0) - BOTH_SIDES)], [SAMPLE, said[SAMPLE]]]
                out[0].append([len(out[1]), len(out[2])])
                out[1].extend([kind, renumber(value, heard) if kind == pointer else value] for kind, value in own)
                out[2].extend(mod[bag[zone][1]:bag[zone + 1][1]])
            begins.setdefault(at, {})[index] = begin
        begins.setdefault(at, {})[-1] = len(out[0])
        out[0].append([len(out[1]), len(out[2])])
        out[1].append([0, 0])
        out[2].append([0, 0, 0, 0, 0])
        for name, layout, rows in ((bags, "<HH", out[0]), (generators, "<HH", out[1]), (modulators, "<HHhHH", out[2])):
            new[name] = b"".join(struct.pack(layout, *row) for row in rows)

    def numbering():
        """Numbers things in the order they are asked for, and gathers the notes that each is for."""
        order, notes = {}, {}

        def number(value, heard):
            notes.setdefault(value, set()).update(heard)
            return order.setdefault(value, len(order))
        return order, notes, number

    begins = {}
    kept = [(i, wanted[one[2], one[1]]) for i, one in enumerate(presets[:-1]) if (one[2], one[1]) in wanted]
    used, notes, number = numbering()
    zones(presets, 3, b"pbag", b"pgen", b"pmod", kept, INSTRUMENT, number)
    new[b"phdr"] = b"".join(struct.pack("<20sHHHIII", *presets[i][:3], begins[3][i], *presets[i][4:]) for i in [*(i for i, _ in kept), -1])
    heard, _, number = numbering()
    zones(instruments, 1, b"ibag", b"igen", b"imod", [(i, notes[i]) for i in used], SAMPLE, number)
    # An instrument of drums is one that a preset in their bank points to.
    bag, gen = records(tables[b"pbag"], "<HH"), records(tables[b"pgen"], "<HH")
    heads = records(tables[b"phdr"], "<20sHHHIII")
    kits = {value for i, one in enumerate(heads[:-1]) if one[2] == DRUMS for kind, value in gen[bag[one[3]][0]:bag[heads[i + 1][3]][0]] if kind == INSTRUMENT}
    bag, gen = records(tables[b"ibag"], "<HH"), records(tables[b"igen"], "<HH")
    drummed = {value for i in kits & used.keys() for kind, value in gen[bag[instruments[i][1]][0]:bag[instruments[i + 1][1]][0]] if kind == SAMPLE}
    new[b"inst"] = b"".join(struct.pack("<20sH", instruments[i][0], begins[1][i]) for i in [*used, -1])

    waves, heads = bytearray(), b""
    for index in heard:
        name, start, end, loop, after, rate, pitch, fine, _, _ = samples[index]
        wave, loop, after = np.frombuffer(sound[start * 2:end * 2], "<i2"), loop - start, after - start
        if index not in drummed and rate > 30000:
            wave, loop, after, rate = halved(wave, loop, after, rate)
        begin = len(waves) // 2
        waves += wave.tobytes() + bytes(92)  # the format wants 46 empty places between two
        heads += struct.pack("<20sIIIIIBbHH", name, begin, begin + len(wave), begin + loop, begin + after, rate, pitch, fine, 0, 1)
    new[b"shdr"] = heads + struct.pack("<20sIIIIIBbHH", *samples[-1])

    order = (b"phdr", b"pbag", b"pmod", b"pgen", b"inst", b"ibag", b"imod", b"igen", b"shdr")
    body = (chunk(b"LIST", b"INFO" + b"".join(chunk(name, data) for name, data in parts[b"INFO"].items()))
            + chunk(b"LIST", b"sdta" + chunk(b"smpl", bytes(waves)))
            + chunk(b"LIST", b"pdta" + b"".join(chunk(name, new[name]) for name in order)))
    Path(small).write_bytes(chunk(b"RIFF", b"sfbk" + body))
    print(f"{len(kept)} instruments, {len(heard)} sounds, {Path(small).stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__":
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    main(*sys.argv[1:])
