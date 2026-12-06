//! Ordered links, direct port of MissionMapGenerator.cs:422-1048. Native
//! Igc/mapmakerigc.cpp ranges are cited at each family; duplicate pairs and
//! parallel pairs (notably DoubleRing at two teams) must not be deduplicated.
use super::{MapGenType as T, Topology};
impl Topology {
    pub(super) fn link_all(&mut self, kind: T, teams: i16) {
        let total = self.clusters.len() as i16;
        let home = self.team_clusters_per_team;
        let per = self.clusters_per_team();
        match kind {
            // Base:858-876.
            T::SINGLE_RING => {
                for a in 0..total - 1 {
                    self.link(a, a + 1);
                }
                self.link(total - 1, 0);
                self.cross_link(home, teams);
            }
            // DoubleRing:1107-1155.
            T::DOUBLE_RING => {
                for a in (0..total).step_by(per as usize) {
                    let wrap = (a + total - 1) % total;
                    for i in 0..home {
                        self.link(a + i, a + home);
                        self.link(a + i, wrap);
                    }
                }
                let mut wrap = total - 1 - self.neutral_clusters_per_team;
                for a in 0..total {
                    if self.cluster_sides[a as usize] != -1 {
                        self.link(a, wrap);
                        wrap = a;
                    }
                }
                wrap = total - 1;
                for a in 0..total {
                    if self.cluster_sides[a as usize] == -1 {
                        self.link(a, wrap);
                        wrap = a;
                    }
                }
            }
            // BigRing:1215-1242.
            T::BIG_RING => {
                let mut wrap = total - 1;
                for a in 0..total {
                    self.link(a, wrap);
                    wrap = a;
                }
                if teams > 2 {
                    for i in 0..teams {
                        let a = i * per;
                        self.link(a + home, (a + 3 + 2 * home) % total);
                        if teams > 3 {
                            self.link(a + home + 1, (total + a - 2) % total);
                        }
                    }
                }
            }
            // HiLo:1328-1369.
            T::HI_LO => {
                if home != 1 {
                    for i in 0..teams {
                        self.link(i * per, i * per + 1);
                    }
                }
                for i in 0..teams {
                    let a = i * per + home;
                    let previous = i * per;
                    let next = ((i + 1) % teams) * per;
                    self.link(a, total - 1);
                    self.link(a, previous);
                    self.link(a, next);
                    self.link(a + 1, a + 2);
                    self.link(a + 1, previous + home - 1);
                    self.link(a + 2, next + home - 1);
                }
            }
            // HiHigher + zero-override subclasses:1483-1544.
            T::HI_HIGHER | T::LARGE_SPLIT | T::INSIDE_OUT => {
                if home != 1 && kind != T::LARGE_SPLIT {
                    for i in 0..teams {
                        self.link(i * per, i * per + 1);
                    }
                }
                for i in 0..teams {
                    let mut p = i * per;
                    let a = p + home;
                    let mut b = a + 1;
                    let c = a + 2;
                    let d = a + 3;
                    let e = a + 4;
                    let mut n = ((i + 1) % teams) * per;
                    if kind == T::INSIDE_OUT {
                        b = p;
                        p = a + 1;
                        n = ((i + 1) % teams) * per + 2;
                    }
                    self.link_kind(b, total - 1, if kind == T::INSIDE_OUT { 5 } else { -1 });
                    self.link(a, b);
                    self.link(b, c);
                    self.link(a, d);
                    self.link(c, e);
                    self.link(d, e);
                    self.link(a, p);
                    self.link(c, n);
                    self.link(d, p + home - 1);
                    self.link(e, n + home - 1);
                }
            }
            // Star:1631-1683, including duplicate even-team opposite links.
            T::STAR => {
                for i in 0..teams {
                    let a = i * per + home;
                    if home == 1 {
                        self.link(a, a - 1);
                        self.link(a + 1, a - 1);
                    } else {
                        self.link(a - 1, a - 2);
                        self.link(a, a - 2);
                        self.link(a + 1, a - 1);
                    }
                    self.link(a, a + 2);
                    self.link(a + 1, a + 2);
                    self.link(a + 1, a + 3);
                    self.link(a + 2, a + 3);
                    self.link(a + 2, a + 4);
                    let previous = (a + total - per) % total;
                    self.link(previous + 3, a);
                    self.link(previous + 3, a + 2);
                    let j = (i + teams / 2) % teams;
                    let opposite = j * per + home;
                    self.link(a + 4, opposite + 4);
                    if teams % 2 != 0 {
                        self.link(a + 4, (opposite + 4 + per) % total);
                    }
                }
            }
            // PinWheel:1859-1899.
            T::PIN_WHEEL => {
                if self.neutral_clusters_per_team != 0 {
                    let mut wrap = -1;
                    let mut first = 0;
                    for a in 0..total {
                        if self.cluster_sides[a as usize] != -1 {
                            self.link(a, a + 1);
                        } else {
                            if wrap != -1 {
                                self.link(a, wrap);
                            } else {
                                first = a;
                            }
                            wrap = a;
                        }
                    }
                    if teams > 2 {
                        self.link(wrap, first);
                    }
                    self.cross_link(home, teams);
                } else {
                    for a in 0..total {
                        if self.cluster_sides[a as usize] != -1 {
                            self.link(a, total - 1);
                        }
                    }
                }
            }
            // DiamondRing:2012-2051.
            T::DIAMOND_RING => {
                for a in (0..total).step_by(per as usize) {
                    let neutral = a + home;
                    for i in 0..home {
                        self.link(a + i, neutral);
                        self.link(a + i, neutral + 1);
                    }
                }
                for a in 0..total {
                    if self.cluster_sides[a as usize] == -1 {
                        self.link(a, (a + per) % total);
                    }
                }
                self.cross_link(home, teams);
            }
            // SnowFlake:2138-2236.
            T::SNOW_FLAKE => {
                for a in (0..total).step_by(per as usize) {
                    if home > 1 {
                        for i in 0..home - 1 {
                            self.link(a + i, a + i + 1);
                        }
                        self.link(a + home - 1, a);
                    }
                    let n = a + home;
                    self.link(n, n + 2);
                    self.link(n + 1, n + 2);
                    match home {
                        3 => {
                            self.link(a + 1, n);
                            self.link(a + 1, n + 1);
                            self.link(a + 2, n);
                            self.link(a + 2, n + 1);
                        }
                        2 => {
                            self.link(a, n);
                            self.link(a, n + 1);
                            self.link(a + 1, n);
                            self.link(a + 1, n + 1);
                        }
                        _ => {
                            self.link(a, n);
                            self.link(a, n + 1);
                        }
                    }
                }
                let mut previous = -1;
                for a in (home..total).step_by(per as usize) {
                    self.link(a, a + 1);
                    if previous != -1 {
                        self.link(previous, a);
                    }
                    previous = a + 1;
                }
                self.link(previous, home);
                self.cross_link(home + 2, teams);
                if teams < 4 {
                    let mut previous = -1;
                    for a in (home + 2..total).step_by(per as usize) {
                        if previous != -1 {
                            self.link(a, previous);
                        }
                        previous = a;
                    }
                    if teams > 2 {
                        self.link(previous, home + 2);
                    }
                }
            }
            // Grid:2364-2414, no iRandomEncounters in C#.
            T::GRID => {
                if home != 1 {
                    for i in 0..teams {
                        self.link(i * per, i * per + 1);
                    }
                }
                for i in 0..teams {
                    let h = i * per;
                    let a = h + home;
                    let b = a + 1;
                    let c = a + 2;
                    let d = a + 3;
                    let next = ((i + 1) % teams) * per;
                    let next_neutral = next + home;
                    self.link(a, b);
                    self.link(b, c);
                    self.link(c, d);
                    self.link(d, a);
                    self.link(c, next_neutral + 1);
                    self.link(d, next_neutral);
                    self.link(a, h + home - 1);
                    self.link(b, h);
                    self.link(c, next);
                    self.link(d, next + home - 1);
                }
            }
            // EastWest:2489-2539; two fixed 13-sector halves.
            T::EAST_WEST => {
                for i in 0..2 {
                    let f = i * 13;
                    let g = f + 1;
                    let a = g + 1;
                    self.link(f, a);
                    self.link(f, a + 1);
                    self.link(f, a + 2);
                    self.link(f, a + 3);
                    self.link(g, a + 4);
                    self.link(g, a + 5);
                    self.link(g, a + 6);
                    self.link(g, a + 7);
                    self.link(a, a + 1);
                    self.link(a + 1, a + 3);
                    self.link(a + 3, a + 2);
                    self.link(a + 2, a);
                    self.link(a + 4, a + 5);
                    self.link(a + 5, a + 7);
                    self.link(a + 7, a + 6);
                    self.link(a + 6, a + 4);
                    self.link(a + 4, a + 1);
                    self.link(a + 8, a + 2);
                    self.link(a + 8, a + 3);
                    self.link(a + 9, a + 3);
                    self.link(a + 9, a + 6);
                    self.link(a + 10, a + 6);
                    self.link(a + 10, a + 7);
                }
                self.link(10, 25);
                self.link(11, 24);
                self.link(12, 23);
            }
            // SplitBase:2606-2625.
            T::SPLIT_BASE => {
                for i in 0..teams {
                    let a = i * per;
                    self.link(a + 1, a + 2);
                    self.link(a + 2, a + 3);
                    self.link(a + 3, (a + 4) % total);
                    self.link(a + 2, (total + a - 1) % total);
                    if teams > 2 {
                        self.link(a + 2, (a + 7) % total);
                        if teams > 3 {
                            self.link(a + 3, (total + a - 2) % total);
                        }
                    }
                }
            }
            // Brawl:1732-1734: confirmed empty method, shared single sector.
            T::BRAWL => (),
            _ => unreachable!("validated topology"),
        }
    }
}
