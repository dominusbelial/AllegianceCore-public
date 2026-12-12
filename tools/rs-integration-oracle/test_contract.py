import copy
import struct
import unittest

from contract import crc, normalize, normalize_packet, canonical_own_status_pose, first_divergence, difference
from observe import STREAMS


def packet(fmid, body):
    value = struct.pack('<HH', len(body) + 4, fmid) + body
    return (value + struct.pack('<I', crc(value))).hex()


def transcript():
    return dict(ready=True, connections=[dict(packets=[packet(35, struct.pack('<IIi', 69001, 5, 1))])],
        rng=dict(total=dict.fromkeys(STREAMS, 0), draws=[]))


SHIP = 8096


def own_status(ship=SHIP, sector=0):
    body = (struct.pack('<h', ship) + b'\0\0' + struct.pack('<hhhh', 1, sector, -1, -1)
        + b'\x03\0\0\0' + struct.pack('<I', 0))
    return packet(90, body)


def own_pose(ship=SHIP, tick=7):
    update = struct.pack('<hH', ship, 0) + bytes(4) + struct.pack('<I', tick) + bytes(35)
    return packet(78, struct.pack('<hh', 0, ship) + update + b'\0')


def join_transcript(packets, ship=SHIP):
    return dict(ready=True, connections=[dict(ship=ship, packets=list(packets), sent=[])],
        requests=[], console=[], rng=dict(total=dict.fromkeys(STREAMS, 0), draws=[]))


MID_TICK = packet(57, b'\x01\x02')          # a per-tick stream message


def joined(ship):
    return packet(95, struct.pack('<h', ship) + bytes(14))


class JoinPairContract(unittest.TestCase):
    """The only order-insensitive surface: adjacent own-ship status/pose pairs."""

    def test_same_join_pair_in_either_arrival_order_normalizes_equal(self):
        head = [own_status(), packet(3, b'')]
        left = join_transcript(head + [own_status(), own_pose()])
        right = join_transcript(head + [own_pose(), own_status()])
        self.assertEqual(normalize(left), normalize(right))
        self.assertEqual(normalize(left)['connections'][0]['packets'][2], own_status())

    def test_later_adjacent_own_pair_is_also_reordered(self):
        # docking-transit showed the same inversion on a later status change.
        head = [own_status(), packet(3, b''), own_status(), own_pose(), MID_TICK]
        left = join_transcript(head + [own_status(sector=3), own_pose(tick=11)])
        right = join_transcript(head + [own_pose(tick=11), own_status(sector=3)])
        self.assertEqual(normalize(left), normalize(right))

    def test_other_adjacent_swap_still_fails(self):
        left = join_transcript([own_status(), packet(3, b''), packet(4, b'abc'), own_status(), own_pose()])
        right = join_transcript([own_status(), packet(4, b'abc'), packet(3, b''), own_status(), own_pose()])
        self.assertNotEqual(normalize(left), normalize(right))
        self.assertEqual(first_divergence(normalize(left), normalize(right))['field'],
            'family.connections[0].packets[1]')

    def test_same_pair_across_a_tick_boundary_still_fails(self):
        # The pair is separated by the tick's own stream traffic (as every tick
        # in these tapes carries), so the status belongs to an earlier tick.
        left = join_transcript([own_status(), packet(3, b''), own_status(sector=3), MID_TICK, own_pose(tick=11)])
        right = join_transcript([own_status(), packet(3, b''), own_pose(tick=11), MID_TICK, own_status(sector=3)])
        self.assertNotEqual(normalize(left), normalize(right))

    def test_same_pair_for_a_teammate_ship_is_not_reordered(self):
        mate, pose = own_status(ship=SHIP + 1), own_pose(ship=SHIP + 1)
        left = join_transcript([own_status(), packet(3, b''), mate, pose])
        right = join_transcript([own_status(), packet(3, b''), pose, mate])
        self.assertNotEqual(normalize(left), normalize(right))

    def test_canonicaliser_ignores_a_transcript_without_a_ship(self):
        packets = [own_status(), own_pose()]
        self.assertEqual(canonical_own_status_pose(packets, None), packets)

    def test_rotation_follows_only_the_announced_replacement(self):
        head = [own_status(), own_pose(), joined(SHIP + 1)]
        status, pose = own_status(SHIP + 1), own_pose(SHIP + 1)
        self.assertEqual(normalize(join_transcript(head + [status, pose])),
            normalize(join_transcript(head + [pose, status])))
        # The retired ship and a different teammate retain exact ordering.
        for other in (SHIP, SHIP + 2):
            status, pose = own_status(other), own_pose(other)
            self.assertNotEqual(normalize(join_transcript(head + [status, pose])),
                normalize(join_transcript(head + [pose, status])))

    def test_replacement_never_normalizes_a_non_adjacent_pair(self):
        head = [joined(SHIP + 1)]
        status, pose = own_status(SHIP + 1), own_pose(SHIP + 1)
        self.assertNotEqual(normalize(join_transcript(head + [status, MID_TICK, pose])),
            normalize(join_transcript(head + [pose, MID_TICK, status])))

    def test_future_announcement_cannot_authorize_an_earlier_pair(self):
        status, pose = own_status(SHIP + 1), own_pose(SHIP + 1)
        self.assertNotEqual(normalize(join_transcript([status, pose, joined(SHIP + 1)])),
            normalize(join_transcript([pose, status, joined(SHIP + 1)])))

    def test_identity_announcement_in_a_multi_message_packet(self):
        data = bytes.fromhex(MID_TICK)[:-4] + bytes.fromhex(joined(SHIP + 1))[:-4]
        announcement = (data + struct.pack('<I', crc(data))).hex()
        status, pose = own_status(SHIP + 1), own_pose(SHIP + 1)
        self.assertEqual(canonical_own_status_pose([announcement, pose, status], None),
            [announcement, status, pose])


class ExactContract(unittest.TestCase):
    def test_extra_draw_caught_even_with_identical_packets(self):
        left = transcript(); right = copy.deepcopy(left)
        right['rng']['total']['mission'] = 1
        right['rng']['draws'].append(dict(stream='mission', operation=1, argumentA=0, argumentB=0, bits='0000000000000000'))
        self.assertEqual(first_divergence(left, right), dict(field='rng.total.mission', expected=0, actual=1))

    def test_typed_draw_mismatch_with_equal_counts(self):
        left = transcript(); left['rng']['total']['map'] = 1
        left['rng']['draws'] = [dict(stream='map', operation=1, argumentA=0, argumentB=0, bits='0000000000000001')]
        right = copy.deepcopy(left); right['rng']['draws'][0]['operation'] = 4
        self.assertEqual(first_divergence(left, right)['field'], 'rng.draws.map[0].operation')

    def test_count_must_account_for_every_record(self):
        left = transcript(); left['rng']['total']['mission'] = 1
        with self.assertRaisesRegex(ValueError, 'every draw'):
            first_divergence(left, copy.deepcopy(left))

    def test_unaccounted_draws_cannot_be_reported_as_a_valid_difference(self):
        left = transcript(); right = copy.deepcopy(left)
        right['rng']['total']['mission'] = 1
        with self.assertRaisesRegex(ValueError, 'every draw'):
            first_divergence(left, right)

    def test_crc_is_validated_before_clock_normalization(self):
        raw = bytearray.fromhex(transcript()['connections'][0]['packets'][0]); raw[8] ^= 1
        with self.assertRaisesRegex(ValueError, 'CRC'):
            normalize_packet(raw.hex())

    def test_only_server_clock_changes_are_normalized(self):
        before = packet(35, struct.pack('<IIi', 69001, 5, 1))
        clock = packet(35, struct.pack('<IIi', 69001, 900, 1))
        client = packet(35, struct.pack('<IIi', 69002, 5, 1))
        self.assertEqual(normalize_packet(before), normalize_packet(clock))
        self.assertNotEqual(normalize_packet(before), normalize_packet(client))

    def test_an_extra_identical_packet_is_not_shed(self):
        left = transcript(); right = copy.deepcopy(left)
        right['connections'][0]['packets'].append(right['connections'][0]['packets'][0])
        self.assertEqual(first_divergence(left, right)['field'], 'family.connections[0].packets[1]')

    def test_first_wire_byte_is_named(self):
        left = transcript(); right = copy.deepcopy(left)
        right['connections'][0]['packets'][0] = packet(35, struct.pack('<IIi', 69002, 5, 1))
        found = first_divergence(left, right)
        self.assertEqual((found['fmid'], found['messageByte']), (35, 4))

    def test_packet_order_is_observable(self):
        left = transcript(); left['connections'][0]['packets'].append(packet(3, b''))
        right = copy.deepcopy(left); right['connections'][0]['packets'].reverse()
        self.assertEqual(first_divergence(left, right)['field'], 'family.connections[0].packets[0]')


if __name__ == '__main__':
    unittest.main()


