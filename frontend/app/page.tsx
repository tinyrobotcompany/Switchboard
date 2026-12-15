import { PlanTabs } from "./_plan/PlanTabs";
import SessionOverview from "./_overview/SessionOverview";

export default function Page() {
  return <PlanTabs sessions={<SessionOverview />} />;
}
