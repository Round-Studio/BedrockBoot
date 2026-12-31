import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'

const routes: Array<RouteRecordRaw> = [
    {
        path: '/',
        name: 'Home',
        component: () => import('../components/views/Home.vue')
    },
    {
        path: '/announcements',
        name: 'Announcements',
        meta: { titleKey: 'announcement.archive' },
        component: () => import('../components/controls/Announcements.vue'),
        props: { archive: true }
    },
    {
        path: '/download',
        name: 'Download',
        meta: { titleKey: 'topbar.download' },
        component: () => import('../components/views/Download.vue')
    },
    {
        path: '/privacyPolicy',
        name: 'PrivacyPolicy',
        meta: { titleKey: 'privacy.title' },
        component: () => import('../components/views/PrivacyPolicy.vue')
    },
    {
        path: '/404',
        name: 'NotFound',
        meta: { titleKey: 'notfound.pageTitle' },
        component: () => import('../components/views/NotFound.vue')
    },
    {
        path: '/:pathMatch(.*)*',
        name: 'CatchAll',
        redirect: '/404'
    }
]

const router = createRouter({
    history: createWebHistory(),
    scrollBehavior(to, from, saved) {
        if (saved) return saved
        if (to.name === 'Announcements' || from.name === 'Announcements') return { top: 0 }
    },
    routes
})

export default router
