import { useQuery } from '@tanstack/react-query'
import type { ReactNode } from 'react'
import { NavLink } from 'react-router'
import { getMe, queryKeys } from '../api/references'
import { TableIcon, UserIcon } from '../components/icons'

interface Feature {
  /** The address of the feature's page. */
  to: string
  label: string
  icon: ReactNode
}

/** The features of the application, in the order they are listed. */
const features: Feature[] = [{ to: '/reference-data', label: 'Reference Data', icon: <TableIcon /> }]

/** The navigation on the left edge, which moves between the features of the application. */
export function FeatureNav() {
  const me = useQuery({ queryKey: queryKeys.me, queryFn: getMe, staleTime: Infinity })

  return (
    <nav className="feature-nav" aria-label="Features">
      <div className="brand">AbcDw</div>
      <ul>
        {features.map((feature) => (
          <li key={feature.to}>
            <NavLink to={feature.to} className={({ isActive }) => (isActive ? 'active' : undefined)}>
              {feature.icon}
              <span>{feature.label}</span>
            </NavLink>
          </li>
        ))}
      </ul>
      {me.data && (
        <div
          className="nav-user"
          title={
            me.data.isSignedIn
              ? 'Changes you make are recorded under this name.'
              : 'There is no sign-in yet. Every change is recorded under this name.'
          }
        >
          <UserIcon />
          <span>{me.data.name}</span>
        </div>
      )}
    </nav>
  )
}
