import React from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import {
  LayoutDashboard,
  Stethoscope,
  Settings,
  LogOut,
  Users,
  Database,
  Activity,
  Microscope,
  ClipboardList,
  FlaskConical,
  Pill,
} from 'lucide-react'
import { useAuth } from '../contexts/AuthContext'
import { defaultPathForUser, type AppModule } from '../utils/permissions'

interface NavItem {
  path: string
  label: string
  icon: React.ComponentType<{ className?: string }>
  module: AppModule
  superAdminOnly?: boolean
  /** Reference tools with no patient data: shown to every signed-in user regardless of module list. */
  openToAll?: boolean
  children?: { path: string; label: string }[]
}

const NAV_ITEMS: NavItem[] = [
  {
    path: '/dashboard',
    label: 'Dashboard',
    icon: LayoutDashboard,
    module: 'dashboard',
  },
  {
    path: '/clinical',
    label: 'Reports',
    icon: Stethoscope,
    module: 'clinical',
    children: [
      { path: '/clinical', label: 'Overview' },
      { path: '/clinical/physician-statistics', label: 'Reporting Dr - Syngo' },
      { path: '/clinical/reporting-dr-cm2', label: 'Reporting Dr - CM2' },
      { path: '/clinical/dr-summary-cm2', label: 'H1 Dr Summary (CM2)' },
      { path: '/clinical/tee-ioe-progress', label: 'TEE/IOE Progress' },
      { path: '/clinical/top-referring-doctors-cm2', label: 'Top Referring Doctors - CM2' },
      { path: '/clinical/xmas-marketing', label: 'Xmas marketing - by Dr' },
      { path: '/clinical/top-referring-practices-cm2', label: 'Top Referring Practices - CM2' },
      { path: '/clinical/xmas-marketing-by-practice', label: 'Xmas marketing - by practice' },
      { path: '/clinical/referrers-growth-cm2', label: 'Referrers Growth by Quarter - CM2' },
      { path: '/clinical/referrers-decline-cm2', label: 'Referrers Decline by Quarter - CM2' },
      { path: '/clinical/referrer-history-cm2', label: 'Search by referrer/practice' },
    ],
  },
  {
    path: '/medications',
    label: 'Medications',
    icon: Pill,
    module: 'medications',
    openToAll: true,
  },
  {
    path: '/research',
    label: 'Research',
    icon: Microscope,
    module: 'research',
    superAdminOnly: true,
  },
  {
    path: '/workllists',
    label: 'Worklists',
    icon: ClipboardList,
    module: 'workllists',
    superAdminOnly: true,
  },
  {
    path: '/sandbox',
    label: 'SandBox',
    icon: FlaskConical,
    module: 'sandbox',
    superAdminOnly: true,
  },
  {
    path: '/admin',
    label: 'Settings',
    icon: Settings,
    module: 'administration',
    children: [
      { path: '/admin', label: 'Overview' },
      { path: '/admin/users', label: 'Users' },
      { path: '/admin/database', label: 'Database' },
      { path: '/admin/health', label: 'System Health' },
      { path: '/admin/version-history', label: 'Version History' },
      { path: '/admin/medications', label: 'Medications' },
    ],
  },
]

export default function Navigation() {
  const location = useLocation()
  const navigate = useNavigate()
  const { username, isAdmin, isSuperAdmin, modules, logout } = useAuth()

  if (location.pathname === '/login') return null

  const medicationsOnly =
    !isAdmin &&
    !isSuperAdmin &&
    modules.includes('medications') &&
    !modules.includes('dashboard') &&
    !modules.includes('clinical')

  const visibleItems = NAV_ITEMS.filter((item) => {
    if (medicationsOnly) return item.module === 'medications'
    if (item.superAdminOnly) return isSuperAdmin
    if (item.openToAll) return true
    return isAdmin || modules.includes(item.module)
  })

  const isActive = (path: string) =>
    location.pathname === path || location.pathname.startsWith(path + '/')

  return (
    <nav className="bg-white shadow-sm border-b">
      <div className="container mx-auto px-4">
        <div className="flex items-center justify-between min-h-16 py-2">
          <div className="flex items-center gap-6">
            <Link to={defaultPathForUser({ username: username ?? '', isAdmin, isSuperAdmin, modules })} className="flex items-center gap-3 shrink-0">
              <img src="/logo_H1.png" alt="Hearts 1st" className="h-16 w-auto" />
              <span className="hidden sm:block text-[55px] font-semibold text-brand-accent leading-none">H1Stats</span>
            </Link>
          </div>

          <div className="flex gap-1 items-center flex-wrap justify-end">
            {visibleItems.map((item) => {
              const Icon = item.icon
              const active = isActive(item.path)
              return (
                <Link
                  key={item.path}
                  to={item.path}
                  className={`
                    flex items-center gap-2 px-3 py-2 rounded-md text-sm font-medium transition-colors
                    ${
                      active
                        ? 'bg-brand-primary-light text-brand-primary border border-brand-primary-border'
                        : 'text-gray-600 hover:bg-gray-100 hover:text-gray-900'
                    }
                  `}
                >
                  <Icon className="h-4 w-4" />
                  {item.label}
                </Link>
              )
            })}
          </div>
        </div>

        {username && (
          <div className="flex items-center justify-between border-t border-gray-100 py-2 text-sm text-gray-600">
            <span>
              Signed in as <strong className="text-brand-primary">{username}</strong>
              {isSuperAdmin ? (
                <span className="ml-2 text-xs bg-brand-primary-light text-brand-primary px-2 py-0.5 rounded">Super Admin</span>
              ) : isAdmin ? (
                <span className="ml-2 text-xs bg-brand-primary-light text-brand-primary px-2 py-0.5 rounded">Admin</span>
              ) : modules.includes('medications') && !modules.includes('dashboard') ? (
                <span className="ml-2 text-xs bg-brand-primary-light text-brand-primary px-2 py-0.5 rounded">Medications</span>
              ) : null}
            </span>
            <button
              type="button"
              onClick={() => {
                logout()
                navigate('/login', { replace: true })
              }}
              className="flex items-center gap-1 text-gray-500 hover:text-brand-accent transition-colors"
            >
              <LogOut className="h-4 w-4" />
              Sign out
            </button>
          </div>
        )}
      </div>
    </nav>
  )
}

export { Users, Database, Activity }
