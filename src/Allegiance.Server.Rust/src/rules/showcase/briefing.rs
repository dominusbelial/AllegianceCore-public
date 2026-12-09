//! P703/P727 plan briefing, `Server.TeamCiv.cs:264-276`.
//! Plan execution/looping is CLIENT/MCP policy; the server transmits the loop
//! flag without advancing a plan or consuming random numbers. H49 owns actual
//! research completion. H53 owns joining; this view also supports re-selection.
//! The fixed H16 wire boundary owns the opaque Brotli envelope. The retained
//! embedded C# host supplies the codec, as for H53's mission briefings; this
//! policy does not add a compressor dependency or copy compressed goldens.
use super::Config;
use crate::data::research::{ResearchPlan, ResearchSettings};

#[derive(Clone, Copy, Debug)]
pub struct Development {
    pub id: Option<i16>,
    pub completed: bool,
}
#[derive(Debug)]
pub struct Briefing<'a> {
    pub epoch: &'a str,
    pub side: i16,
    pub plan: &'a ResearchPlan,
    pub settings: &'a ResearchSettings,
    pub income_multiplier: f64,
    pub tech_mode: &'a str,
    pub research_time_scale: f64,
    pub loop_plans: bool,
    developments: &'a [Development],
}
impl Briefing<'_> {
    pub fn completed_developments(&self) -> impl Iterator<Item = i16> + '_ {
        self.developments
            .iter()
            .filter(|d| d.completed)
            .filter_map(|d| d.id)
    }
}
impl Config {
    pub fn briefing<'a>(
        &'a self,
        epoch: &'a str,
        side: i16,
        plan: Option<&'a ResearchPlan>,
        settings: &'a ResearchSettings,
        developments: &'a [Development],
    ) -> Option<Briefing<'a>> {
        Some(Briefing {
            epoch,
            side,
            plan: plan?,
            settings,
            income_multiplier: self.income_multiplier,
            tech_mode: &self.tech_mode,
            research_time_scale: self.effective_research_scale(),
            loop_plans: self.loop_plans,
            developments,
        })
    }
}
