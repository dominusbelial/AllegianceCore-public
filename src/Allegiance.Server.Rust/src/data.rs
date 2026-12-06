//! Immutable decoded data and cold boot tables (§5). RS-H18/19 cover IGC
//! records/catalogs, RS-H20 hull geometry, and RS-H21 authored-map bootstrap.
//! RS-H22 adds topologies/RNG; RS-H23 completes generated and authored population.
//! There is no simulation here.

pub mod canonical;
pub mod catalog;
pub mod catalog_files;
pub mod core_cache;
pub mod core_parts;
pub mod cvh;
pub mod file_map;
pub mod igc;
pub mod net_random;
pub mod population;
pub mod records;
pub mod research;
pub mod topology;
