"use client";

// A client page: the Sessions tab's content is a render function, which only a client component can pass on.

import { PlanTabs } from "./_plan/PlanTabs";
import SessionOverview from "./_overview/SessionOverview";

export default function Page() {
  return <PlanTabs sessions={(view) => <SessionOverview {...view} />} />;
}
