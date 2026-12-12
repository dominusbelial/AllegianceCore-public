"""The UDP variance contract preserves payloads, lanes and multiplicities."""
import copy
import struct
import unittest
import periodic_compare as p
import udp_join
from normal_game import replay_contract
from check import crc


def frame(fmid):
    width = {78:56,176:36,57:12,179:21,206:8,208:6,220:8}.get(fmid,4)
    data = bytearray(width)
    struct.pack_into('<HH',data,0,width,fmid)
    return {'Fmid':fmid,'Hex':data.hex()}


def observation():
    return {'Frames':[frame(i) for i in (2,78,176,57,179,206,220,208,128)]}


class PeriodicComparisonTests(unittest.TestCase):
    def setUp(self):
        self.sample = observation()
        self.reference = p.calibrated([self.sample,copy.deepcopy(self.sample)])

    def test_independent_lane_interleaving_preserves_all_messages(self):
        actual = copy.deepcopy(self.sample)
        actual['Frames'][1:8] = reversed(actual['Frames'][1:8])
        receipt = p.compare(self.reference,actual)
        self.assertEqual(receipt['accounted'],9)

    def test_each_observed_lane_multiplicity_is_checked(self):
        actual = copy.deepcopy(self.sample)
        actual['Frames'].insert(2,frame(176))
        self.assertEqual(p.compare(self.reference,actual)['accounted'],10)
        actual['Frames'].insert(2,frame(176))
        with self.assertRaisesRegex(AssertionError,'lane count'):
            p.compare(self.reference,actual)

    def test_missing_periodic_family_is_rejected(self):
        actual = copy.deepcopy(self.sample)
        actual['Frames'].pop(4)
        with self.assertRaisesRegex(AssertionError,'family missing'):
            p.compare(self.reference,actual)

    def test_every_repeated_payload_is_compared(self):
        actual = copy.deepcopy(self.sample)
        extra = frame(220)
        extra['Hex'] = extra['Hex'][:-2]+'01'
        actual['Frames'].insert(7,extra)
        with self.assertRaisesRegex(AssertionError,'payload differs'):
            p.compare(self.reference,actual)

    def test_ordinary_order_is_not_normalized(self):
        actual = copy.deepcopy(self.sample)
        actual['Frames'][0],actual['Frames'][-1] = actual['Frames'][-1],actual['Frames'][0]
        with self.assertRaisesRegex(AssertionError,'ordered UDP lane'):
            p.compare(self.reference,actual)

    def test_crc_and_packet_boundaries_are_preserved(self):
        packets = []
        for message in self.sample['Frames']:
            data = bytes.fromhex(message['Hex'])
            packets.append((data+struct.pack('<I',crc(data))).hex())
        self.assertEqual(len(udp_join.connection(packets)['ordered']),2)
        packets[3] = packets[3][:-2]+'ff'
        with self.assertRaisesRegex(AssertionError,'outgoing CRC'):
            udp_join.connection(packets)


class MigrationComparisonTests(unittest.TestCase):
    def setUp(self):
        self.packets=[]
        for fmid in (2,78,38,57):
            data=bytes.fromhex(frame(fmid)['Hex'])
            self.packets.append((data+struct.pack('<I',crc(data))).hex())

    def test_udp_cross_lane_order_changes_preserve_complete_packets(self):
        actual=self.packets.copy()
        actual[1],actual[2]=actual[2],actual[1]
        self.assertEqual(replay_contract(self.packets,'udp'),replay_contract(actual,'udp'))
        self.assertNotEqual(replay_contract(self.packets,'tcp'),replay_contract(actual,'tcp'))

    def test_missing_or_extra_migration_packet_is_not_normalized(self):
        expected=replay_contract(self.packets,'udp')
        self.assertNotEqual(expected,replay_contract(self.packets[:1]+self.packets[2:],'udp'))
        self.assertNotEqual(expected,replay_contract(self.packets+self.packets[1:2],'udp'))

    def test_corrupt_crc_and_changed_packet_boundaries_are_caught(self):
        actual=self.packets.copy();actual[1]=actual[1][:-2]+'ff'
        with self.assertRaisesRegex(AssertionError,'migration frame CRC'):
            replay_contract(actual,'udp')
        one,two=bytes.fromhex(self.packets[0]),bytes.fromhex(self.packets[2])
        combined=one[:-4]+two[:-4]
        joined=(combined+struct.pack('<I',crc(combined))).hex()
        self.assertNotEqual(replay_contract([self.packets[0],self.packets[2]],'udp'),replay_contract([joined],'udp'))

    @staticmethod
    def own_packet(fmid,ship):
        data=bytearray({90:24,78:56,95:20}[fmid])
        struct.pack_into('<HH',data,0,len(data),fmid)
        struct.pack_into('<h',data,6 if fmid==78 else 4,ship)
        return (data+struct.pack('<I',crc(data))).hex()

    def test_adjacent_own_pair_is_canonical_on_both_stream_transports(self):
        status,pose=[self.own_packet(fmid,8097) for fmid in (90,78)]
        joined=self.own_packet(95,8097)
        for transport in ('tcp','ws'):
            expected=replay_contract([joined,status,pose],transport,8096)
            self.assertEqual(expected,replay_contract([joined,pose,status],transport,8096))
            self.assertEqual(len(expected),3)

    def test_non_adjacent_and_non_own_pair_reorders_still_fail(self):
        status,pose=[self.own_packet(fmid,8097) for fmid in (90,78)]
        joined=self.own_packet(95,8097)
        for transport in ('tcp','ws'):
            for left,right in (
                ([status,pose],[pose,status]),  # another ship, no announcement
                ([joined,status,self.packets[0],pose],[joined,pose,self.packets[0],status]),
            ):
                self.assertNotEqual(replay_contract(left,transport,8096),replay_contract(right,transport,8096))

    def test_replaced_ship_pair_and_repeated_packets_remain_exact(self):
        joined=self.own_packet(95,8097)
        old_status,old_pose=[self.own_packet(fmid,8096) for fmid in (90,78)]
        status,pose=[self.own_packet(fmid,8097) for fmid in (90,78)]
        for transport in ('tcp','ws'):
            self.assertNotEqual(replay_contract([joined,old_status,old_pose],transport,8096),
                replay_contract([joined,old_pose,old_status],transport,8096))
            self.assertNotEqual(replay_contract([joined,status,pose],transport,8096),
                replay_contract([joined,status,pose,pose],transport,8096))


if __name__ == '__main__':
    unittest.main()
