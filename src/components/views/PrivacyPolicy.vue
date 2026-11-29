<script setup lang="ts">
import { t } from '../../i18n'
</script>

<template>
  <div class="header">
    <h1>{{ t('privacy.title') }}</h1>
  </div>

  <p>{{ t('privacy.mustAgree') }}</p>
  <p v-if="t('privacy.disclaimer')" class="disclaimer">{{ t('privacy.disclaimer') }}</p>

  <h1>{{ t('privacy.privacyTitle') }}</h1>
  <p>{{ t('privacy.privacyUpdated') }}</p>

  <p>{{ t('privacy.intro') }}</p>

  <h2>{{ t('privacy.notesTitle') }}</h2>

  <p>{{ t('privacy.notes1') }}</p>
  <p>{{ t('privacy.notes2') }}</p>

  <h2>{{ t('privacy.collectionTitle') }}</h2>

  <p>{{ t('privacy.collection1') }}</p>
  <p>{{ t('privacy.collection2') }}</p>

  <h2>{{ t('privacy.scopeTitle') }}</h2>

  <p>{{ t('privacy.scopeDevice') }}</p>
  <p>{{ t('privacy.scopeSystem') }}</p>

  <h1>{{ t('privacy.termsTitle') }}</h1>

  <p>{{ t('privacy.termsUpdated') }}</p>
  <p>{{ t('privacy.termsDefault') }}</p>

  <h2>{{ t('privacy.statementTitle') }}</h2>

  <p>{{ t('privacy.statement1') }}</p>
  <p>{{ t('privacy.statement2') }}</p>
  <p>{{ t('privacy.statement3') }}</p>
  <p>{{ t('privacy.statement4') }}</p>

  <h2>{{ t('privacy.complianceTitle') }}</h2>
  <p>{{ t('privacy.complianceIntro') }}</p>
  <p>{{ t('privacy.rule1') }}</p>
  <p>{{ t('privacy.rule2') }}</p>
  <p>{{ t('privacy.rule3') }}</p>

  <p>{{ t('privacy.final') }}</p>
</template>

<style scoped>
.disclaimer {
  font-size: 13px;
  opacity: 0.6;
}
</style>