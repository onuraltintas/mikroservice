import { Component, OnInit, signal, effect, inject, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { takeUntil, finalize } from 'rxjs/operators';
import { forkJoin } from 'rxjs';
import { BaseComponent } from '../../../core/components/base.component';
import { AuthService } from '../../../core/services/auth.service';
import { AssessmentService, AssessmentFollowUpPlanDto } from '../../../services/assessment.service';
import { FormsModule } from '@angular/forms';
import { GamificationService } from '../../../core/services/gamification.service';
import { CountUpDirective } from '../../../shared/directives/count-up.directive';
import { DailyPlanWidgetComponent } from './widgets/daily-plan-widget.component';
import { PerformanceAnalysisWidgetComponent } from './widgets/performance-analysis-widget.component';
import { StreakWidgetComponent } from './widgets/streak-widget.component';
import { LevelBadgesWidgetComponent } from './widgets/level-badges-widget.component';
import { QuickAccessWidgetComponent } from './widgets/quick-access-widget.component';
import { ExerciseProgramService } from '../../../core/services/exercise-program.service';
import { NextProgramRecommendation, StudentProgramService } from '../../../core/services/student-program.service';

import { QuoteWidgetComponent } from './widgets/quote-widget.component';
import { AssignmentsWidgetComponent } from './widgets/assignments-widget.component';

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    CountUpDirective,
    DailyPlanWidgetComponent,
    StreakWidgetComponent,
    LevelBadgesWidgetComponent,
    PerformanceAnalysisWidgetComponent,
    QuickAccessWidgetComponent,
    QuoteWidgetComponent,
    AssignmentsWidgetComponent
  ],
  templateUrl: './dashboard-new.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './dashboard-new.component.scss'
})
export class DashboardNewComponent extends BaseComponent implements OnInit {
  private exerciseService = inject(ExerciseProgramService);
  private studentProgramService = inject(StudentProgramService);
  private gamificationService = inject(GamificationService);
  // snackBar inherited from BaseComponent via toaster

  currentUser: any;
  // loading inherited from BaseComponent
  showAssessmentBanner = signal(false);

  // Dashboard stats
  todayProgress = signal(0);
  /** Today's exercises: how many there are and how many are left (hero line and its button). */
  todayTotal = signal(0);
  todayRemaining = signal(0);
  currentStreak = signal(0);
  /** Sunucudaki program adı "Genç — Seviye 5 — …" biçiminde; bilgi satırında virgülle okunur. */
  programLabel(): string { return this.programName().split(' — ').join(', '); }
  successRate = signal(0);
  currentLevel = signal(0);
  currentXP = signal(0);

  // Program info
  programName = signal('Program');
  currentWeek = signal(1);
  currentDay = signal(1);
  totalWeeks = signal(0);
  totalDays = signal(0);
  completedExercises = signal(0);
  hasProgram = signal<boolean | null>(null);
  programCompleted = signal(false);
  nextAssessmentPhase = signal<number | null>(null);
  assessmentPlanError = signal(false);
  assessmentWaitUntil = signal<string | null>(null);
  nextProgramRecommendation = signal<NextProgramRecommendation | null>(null);
  nextProgramStarting = signal(false);
  nextProgramError = signal<string | null>(null);
  overrideAcknowledged = false;
  followUps = signal<AssessmentFollowUpPlanDto[]>([]);
  followUpError = signal(false);

  constructor(
    private authService: AuthService,
    private router: Router,
    private assessmentService: AssessmentService
  ) {
    super();
    this.currentUser = this.authService.currentUserValue;

    // Check assessment completion status
    effect(() => {
      const hasCompleted = this.assessmentService.hasCompleted();
      // If assessment is NOT completed, show banner.
      // But if user has NO program (and assessment is done maybe?), show empty state instead of banner?
      // For now, let's keep banner logic as is.
      this.showAssessmentBanner.set(!hasCompleted);
    });
  }

  ngOnInit(): void {
    // Only load data if user is authenticated
    if (!this.currentUser) {
      this.router.navigate(['/login']);
      return;
    }

    // Check assessment status
    this.checkAssessmentStatus();

    // Load dashboard stats
    this.loadDashboardStats();
    this.loadFollowUps();
  }

  override ngOnDestroy(): void {
    super.ngOnDestroy();
  }

  checkAssessmentStatus(): void {
    if (!this.currentUser) return;

    this.assessmentService.getAssessmentStatus()
      .pipe(takeUntil(this.destroy$))
      .subscribe({
        error: (error) => {
          console.error('Error checking assessment status:', error);
          // Don't show error toast for status check, just log it.
          // this.handleError(error, 'Değerlendirme durumu kontrol edilirken hata oluştu');
        }
      });
  }

  loadDashboardStats(): void {
    this.loading.set(true);

    // Load today's progress
    this.exerciseService.getTodayExercises({ headers: { 'X-Skip-Error-Toast': 'true' } })
      .pipe(
        takeUntil(this.destroy$),
        // finalize handled in forkJoin or manually
      )
      .subscribe({
        next: (exercises: any[]) => {
          const completed = exercises.filter((e: any) => e.isCompleted).length;
          const total = exercises.length;
          this.todayProgress.set(total > 0 ? Math.round((completed / total) * 100) : 0);
          this.todayTotal.set(total);
          this.todayRemaining.set(Math.max(0, total - completed));
        },
        error: (error) => {
          // Silent fail for today exercises if main program fails
          console.warn('Error loading today exercises (might be due to no program):', error);
        }
      });

    // Load overall progress and achievements
    forkJoin({
      progress: this.exerciseService.getMyProgress({ headers: { 'X-Skip-Error-Toast': 'true' } }),
      allAchievements: this.gamificationService.getAllAchievements(),
      userAchievements: this.gamificationService.getUserAchievements()
    })
      .pipe(
        takeUntil(this.destroy$),
        finalize(() => this.loading.set(false))
      )
      .subscribe({
        next: ({ progress, allAchievements, userAchievements }) => {
          this.programCompleted.set(!!progress?.completedDate);
          if (progress?.completedDate) {
            this.loadCompletionAssessmentPlan();
            this.loadNextProgramRecommendation();
          } else this.nextProgramRecommendation.set(null);
          if (!progress) {
            // An authenticated student can have a valid subscription before a
            // training program is assigned. Keep that state explicit instead
            // of rendering zero-valued program stats as if a program existed.
            this.hasProgram.set(false);
            this.currentStreak.set(0);
            this.successRate.set(0);
            this.currentLevel.set(1);
            this.currentXP.set(0);
            this.programName.set('Program Bekleniyor');
            this.currentWeek.set(1);
            this.currentDay.set(1);
            this.totalWeeks.set(0);
            this.totalDays.set(0);
            this.completedExercises.set(0);
            return;
          }

          this.hasProgram.set(true);

          // Program info
          this.programName.set(progress.templateName || 'Hızlı Okuma Programı');
          this.currentWeek.set(progress.currentWeek || 1);
          this.currentDay.set(progress.currentDay || 1);
          this.totalWeeks.set(progress.totalWeeks || 0);
          this.totalDays.set(progress.totalDays || 0);
          this.completedExercises.set(progress.totalExercisesCompleted || 0);
          this.successRate.set(Math.round(progress.averageSuccessRate || 0));

          // Gamification Stats (from GamificationService)
          this.gamificationService.getUserGameification().subscribe(ug => {
            if (ug) {
              this.currentStreak.set(ug.currentStreak);
              this.currentLevel.set(ug.currentLevel);
              this.currentXP.set(ug.totalXP);
            } else {
              // Fallback if no gamification record yet
              this.currentStreak.set(progress.currentStreak || 0);
              this.currentLevel.set(progress.currentDifficultyLevel || 1);

              // Calculate Badge XP fallback
              const badgeXP = userAchievements.reduce((total, ua) => {
                const achievement = allAchievements.find(a => a.id === ua.achievementId);
                return total + (achievement?.xpReward || 0);
              }, 0);
              const level = progress.currentDifficultyLevel || 1;
              const streak = progress.currentStreak || 0;
              this.currentXP.set(((level - 1) * 200) + (streak * 10) + badgeXP);
            }
          });
        },
        error: (error) => {
          // If 404, it means user has no program yet (new user)
          if (error.status === 404) {
            this.hasProgram.set(false); // No program
            this.currentStreak.set(0);
            this.successRate.set(0);
            this.currentLevel.set(1);
            this.currentXP.set(0);
            this.programName.set('Program Bekleniyor');
            // Silent return, no console error
          } else {
            console.error('Error loading progress:', error);
            this.handleError(error, 'İlerleme verileri yüklenirken hata oluştu');
          }
        }
      });
  }



  goToDailyPlan(): void {
    this.router.navigate(['/student/daily-exercises']);
  }

  goToExercises(): void {
    this.router.navigate(['/student/daily-exercises']);
  }

  goToTodayExercises(): void {
    this.router.navigate(['/student/daily-exercises']);
  }

  goToHistoricalExercises(): void {
    this.router.navigate(['/student/daily-exercises'], {
      queryParams: { tab: 'history' }
    });
  }

  createPlan(): void {
    this.router.navigate(['/student/daily-exercises']);
  }

  logout(): void {
    this.authService.logout();
    this.router.navigate(['/login']);
  }

  loadNextProgramRecommendation(): void {
    this.nextProgramRecommendation.set(null);
    this.nextProgramError.set(null);
    this.studentProgramService.getNextRecommendation().pipe(takeUntil(this.destroy$)).subscribe({
      next: recommendation => this.nextProgramRecommendation.set(recommendation),
      error: () => this.nextProgramError.set('Program önerisi yüklenemedi. Lütfen yeniden dene.')
    });
  }

  confirmNextProgram(useHigher = false): void {
    const recommendation = this.nextProgramRecommendation();
    if (!recommendation || recommendation.requiresStaffApproval || this.nextProgramStarting()) return;
    if (useHigher && (!recommendation.higherOption || !this.overrideAcknowledged)) return;
    this.nextProgramStarting.set(true);
    this.nextProgramError.set(null);
    this.studentProgramService.confirmNextProgram({ templateId: useHigher ? recommendation.higherOption!.templateId : recommendation.templateId,
      sourceProgressId: recommendation.sourceProgressId, assessmentAttemptId: recommendation.assessmentAttemptId,
      ...(useHigher ? { overrideAcknowledged: true } : {}) })
      .pipe(takeUntil(this.destroy$), finalize(() => this.nextProgramStarting.set(false))).subscribe({
        next: () => this.loadDashboardStats(),
        error: error => this.nextProgramError.set(error?.error?.message || 'Program başlatılamadı. Lütfen öneriyi yenileyin.')
      });
  }

  requestNextProgram(useHigher = false): void {
    const recommendation = this.nextProgramRecommendation();
    if (!recommendation?.requiresStaffApproval || this.nextProgramStarting()
      || (useHigher && (!recommendation.higherOption || !this.overrideAcknowledged))) return;
    this.nextProgramStarting.set(true);
    this.nextProgramError.set(null);
    this.studentProgramService.requestNextProgram({ templateId: useHigher ? recommendation.higherOption!.templateId : recommendation.templateId,
      sourceProgressId: recommendation.sourceProgressId, assessmentAttemptId: recommendation.assessmentAttemptId,
      ...(useHigher ? { overrideAcknowledged: true } : {}) })
      .pipe(takeUntil(this.destroy$), finalize(() => this.nextProgramStarting.set(false))).subscribe({
        next: () => this.loadNextProgramRecommendation(),
        error: error => this.nextProgramError.set(error?.error?.message || 'Geçiş talebi gönderilemedi.')
      });
  }

  loadFollowUps(): void {
    this.followUpError.set(false);
    this.assessmentService.getFollowUpPlans().pipe(takeUntil(this.destroy$)).subscribe({
      next: plans => this.followUps.set(plans), error: () => this.followUpError.set(true)
    });
  }

  startFollowUp(item: AssessmentFollowUpPlanDto): void {
    if (!item.plan.nextPhase) return;
    this.router.navigate(['/student/assessment'], { queryParams: { phase: item.plan.nextPhase, programProgressId: item.programProgressId } });
  }

  followUpLabel(phase: number): string {
    return ({ 2: 'Eğitim sonrası', 3: 'Kalıcılık', 4: 'Transfer' } as Record<number, string>)[phase] || 'Ölçüm';
  }

  loadCompletionAssessmentPlan(): void {
    this.nextAssessmentPhase.set(null);
    this.assessmentPlanError.set(false);
    this.assessmentWaitUntil.set(null);
    this.assessmentService.getPhasePlan().pipe(takeUntil(this.destroy$)).subscribe({
      next: plan => {
        this.nextAssessmentPhase.set(plan.nextPhase ?? null);
        const waiting = plan.phases.filter(item => item.status === 1 && item.availableAt)
          .sort((a, b) => Date.parse(a.availableAt!) - Date.parse(b.availableAt!));
        this.assessmentWaitUntil.set(waiting[0]?.availableAt ?? null);
      },
      error: () => this.assessmentPlanError.set(true)
    });
  }

  startAssessment(phase = 1): void {
    this.router.navigate(['/student/assessment'], { queryParams: { phase } });
  }

  getInitials(firstName?: string, lastName?: string): string {
    if (!firstName && !lastName) return '';
    return `${(firstName?.charAt(0) || '').toUpperCase()}${(lastName?.charAt(0) || '').toUpperCase()}`;
  }

}
