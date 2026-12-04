import { Outlet } from 'react-router'
import { ReferenceList } from './ReferenceList'

/** The Reference Data feature: the list of references, and beside it the one that is open. */
export function ReferenceDataPage() {
  return (
    <div className="split">
      <ReferenceList />
      <section className="split-main">
        <Outlet />
      </section>
    </div>
  )
}
