<script setup lang="ts">
import { t } from '../../i18n'
</script>

<template>
  <h1>{{ t('notfound.title') }}</h1>
  <p>{{ t('notfound.desc') }}</p>

  <router-link to="/" custom v-slot="{ navigate }">
    <button @click="navigate" style="margin-top: 18px;">
      <p>{{ t('notfound.backHome') }}</p>
    </button>
  </router-link>
</template>

<style scoped>

</style>