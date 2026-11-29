import React, { useEffect, useState } from "react";
import { useSubbarSetter } from "../../layout/useSubbar.js";
import SubAction from "../../ui/SubAction.jsx";
import { tr } from "../../app/uiText.js";
import { SectionNavigationProvider, SectionNavigationHeader } from "../../ui/SectionNavigation.jsx";
import SystemStatistics from "./SystemStatistics.jsx";

export default function SystemStatisticsPage() {
  const setContent = useSubbarSetter();
  const [refreshTick, setRefreshTick] = useState(0);

  useEffect(() => {
    const refresh = () => setRefreshTick((t) => t + 1);
    setContent(<SubAction icon="refresh" label="Rafraîchir" onClick={refresh} />);
    return () => setContent(null);
  }, [setContent]);

  return (
    <SectionNavigationProvider>
    <div className="page page--system section-navigation-page">
      <SectionNavigationHeader>
        <div>
          <h1>{tr("Statistiques", "Statistics")}</h1>
          <div className="muted">{tr("Activité et performances de Feedarr", "Feedarr activity and performance")}</div>
        </div>
      </SectionNavigationHeader>
      <SystemStatistics refreshKey={refreshTick} />
    </div>
    </SectionNavigationProvider>
  );
}
