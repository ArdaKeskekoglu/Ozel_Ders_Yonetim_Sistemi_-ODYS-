(function () {
    "use strict";

    function initAttendancePaymentModal() {
        const modalEl = document.getElementById("odysAttendancePaymentModal");
        const formEl = document.getElementById("odysAttendancePaymentForm");
        if (!modalEl || !formEl || typeof bootstrap === "undefined") {
            return;
        }

        const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
        const lessonIdInput = document.getElementById("apLessonId");
        const studentSubjectEl = document.getElementById("apLessonStudentSubject");
        const metaEl = document.getElementById("apLessonMeta");
        const errorAlertEl = document.getElementById("apErrorAlert");
        const broughtYesRadio = document.getElementById("apBroughtYes");
        const broughtNoRadio = document.getElementById("apBroughtNo");
        const paymentFieldsContainer = document.getElementById("apPaymentFieldsContainer");
        const amountInput = document.getElementById("apPaymentAmount");
        const methodSelect = document.getElementById("apPaymentMethod");
        const noteInput = document.getElementById("apNote");
        const submitBtn = document.getElementById("apSubmitBtn");

        let isSubmitting = false;

        function clearError() {
            errorAlertEl.textContent = "";
            errorAlertEl.classList.add("d-none");
        }

        function showError(message) {
            errorAlertEl.textContent = message;
            errorAlertEl.classList.remove("d-none");
        }

        function togglePaymentFields() {
            const brought = broughtYesRadio.checked;
            if (brought) {
                paymentFieldsContainer.classList.remove("d-none");
                amountInput.setAttribute("required", "required");
            } else {
                paymentFieldsContainer.classList.add("d-none");
                amountInput.removeAttribute("required");
            }
            clearError();
        }

        broughtYesRadio.addEventListener("change", togglePaymentFields);
        broughtNoRadio.addEventListener("change", togglePaymentFields);

        document.addEventListener("click", function (event) {
            const trigger = event.target.closest("[data-odys-attendance-modal]");
            if (!trigger) {
                return;
            }

            event.preventDefault();
            clearError();

            const lessonId = trigger.getAttribute("data-lesson-id") || "";
            const studentName = trigger.getAttribute("data-student-name") || "Öğrenci";
            const subjectName = trigger.getAttribute("data-subject-name") || "Ders";
            const lessonInfo = trigger.getAttribute("data-lesson-info") || "";
            const sessionFee = trigger.getAttribute("data-session-fee") || "";

            lessonIdInput.value = lessonId;
            studentSubjectEl.textContent = studentName + " — " + subjectName;
            metaEl.textContent = lessonInfo + (sessionFee ? " • Ders ücreti: " + sessionFee + " ₺" : "");

            // Varsayılan olarak "Para getirmedi" seçili açılır; öğretmen "Para getirdi" seçerse tutar alanı görünür
            broughtNoRadio.checked = true;
            broughtYesRadio.checked = false;
            amountInput.value = sessionFee;
            methodSelect.value = "Cash";
            noteInput.value = "";
            togglePaymentFields();

            modal.show();
        });

        formEl.addEventListener("submit", async function (event) {
            event.preventDefault();
            if (isSubmitting) {
                return;
            }

            clearError();

            if (broughtYesRadio.checked && !amountInput.value.trim()) {
                showError("Lütfen öğrencinin getirdiği tutarı giriniz.");
                amountInput.focus();
                return;
            }

            isSubmitting = true;
            submitBtn.disabled = true;
            const originalText = submitBtn.textContent;
            submitBtn.textContent = "Kaydediliyor...";

            try {
                const formData = new FormData(formEl);
                if (!broughtYesRadio.checked) {
                    formData.set("PaymentAmount", "");
                }

                const response = await fetch(formEl.action, {
                    method: "POST",
                    body: formData,
                    headers: {
                        "X-Requested-With": "XMLHttpRequest"
                    }
                });

                const data = await response.json().catch(function () {
                    return null;
                });

                if (!response.ok || !data || !data.succeeded) {
                    const errMsg = (data && Array.isArray(data.errors) && data.errors.length > 0)
                        ? data.errors.join(" ")
                        : "İşlem kaydedilirken bir hata oluştu. Lütfen girdiğiniz bilgileri kontrol ediniz.";
                    showError(errMsg);
                    return;
                }

                modal.hide();
                window.location.reload();
            } catch (_err) {
                showError("Sunucuya bağlanılamadı. Lütfen tekrar deneyiniz.");
            } finally {
                isSubmitting = false;
                submitBtn.disabled = false;
                submitBtn.textContent = originalText;
            }
        });
    }

    function initPaymentsEditModeToggle() {
        const toggleBtn = document.getElementById("odysToggleEditModeBtn");
        if (!toggleBtn) {
            return;
        }

        const indicator = document.getElementById("odysEditModeIndicator");
        let isEditMode = false;

        function applyEditModeState() {
            const rowButtons = document.querySelectorAll("[data-odys-correct-payment-btn]");
            rowButtons.forEach(function (btn) {
                btn.disabled = !isEditMode;
            });

            toggleBtn.setAttribute("aria-pressed", isEditMode ? "true" : "false");
            if (isEditMode) {
                toggleBtn.textContent = "Düzeltmeyi Bitir";
                toggleBtn.classList.remove("btn-outline-secondary");
                toggleBtn.classList.add("btn-warning");
                if (indicator) {
                    indicator.classList.remove("d-none");
                }
            } else {
                toggleBtn.textContent = "Ödeme Düzelt";
                toggleBtn.classList.remove("btn-warning");
                toggleBtn.classList.add("btn-outline-secondary");
                if (indicator) {
                    indicator.classList.add("d-none");
                }
            }
        }

        toggleBtn.addEventListener("click", function () {
            isEditMode = !isEditMode;
            applyEditModeState();
        });

        applyEditModeState();
    }

    function parseTurkishCurrencyJs(raw) {
        if (!raw || typeof raw !== "string") {
            return null;
        }
        let s = raw.trim().replace(/₺$/u, "").replace(/^₺/u, "").replace(/TL$/iu, "").trim();
        if (!s || !/^[0-9.,]+$/.test(s)) {
            return null;
        }
        if (s.startsWith(".") || s.startsWith(",") || s.endsWith(".") || s.endsWith(",")) {
            return null;
        }

        const hasDot = s.includes(".");
        const hasComma = s.includes(",");
        let invariant = "";

        if (hasDot && hasComma) {
            const firstComma = s.indexOf(",");
            const lastComma = s.lastIndexOf(",");
            const lastDot = s.lastIndexOf(".");
            if (firstComma !== lastComma || lastDot > firstComma) {
                return null;
            }
            const intPart = s.slice(0, firstComma);
            const fracPart = s.slice(firstComma + 1);
            const groups = intPart.split(".");
            if (groups.length < 2 || groups[0].length < 1 || groups[0].length > 3 || groups.slice(1).some(g => g.length !== 3)) {
                return null;
            }
            if (fracPart.length < 1 || fracPart.length > 2) {
                return null;
            }
            invariant = intPart.replaceAll(".", "") + "." + fracPart;
        } else if (hasComma) {
            if (s.indexOf(",") !== s.lastIndexOf(",")) {
                return null;
            }
            const [intPart, fracPart] = s.split(",");
            if (!intPart || fracPart.length < 1 || fracPart.length > 2) {
                return null;
            }
            invariant = intPart + "." + fracPart;
        } else if (hasDot) {
            const parts = s.split(".");
            if (parts.length === 2) {
                const [intPart, rightPart] = parts;
                if (rightPart.length === 1 || rightPart.length === 2) {
                    invariant = intPart + "." + rightPart;
                } else if (rightPart.length === 3 && intPart.length >= 1 && intPart.length <= 3 && intPart !== "0") {
                    invariant = intPart + rightPart;
                } else {
                    return null;
                }
            } else {
                if (parts[0].length < 1 || parts[0].length > 3 || parts.slice(1).some(g => g.length !== 3)) {
                    return null;
                }
                invariant = s.replaceAll(".", "");
            }
        } else {
            invariant = s;
        }

        const num = Number(invariant);
        if (!Number.isFinite(num) || num < 0) {
            return null;
        }
        return Math.round(num * 100) / 100;
    }

    function formatTrCurrency(amount) {
        return new Intl.NumberFormat("tr-TR", {
            minimumFractionDigits: 2,
            maximumFractionDigits: 2
        }).format(amount) + " ₺";
    }

    function generateRequestId() {
        if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
            return crypto.randomUUID();
        }
        return "req-" + Date.now() + "-" + Math.random().toString(36).slice(2, 10);
    }

    function initCollectPaymentModal() {
        const modalEl = document.getElementById("odysCollectPaymentModal");
        const formEl = document.getElementById("odysCollectPaymentForm");
        if (!modalEl || !formEl || typeof bootstrap === "undefined") {
            return;
        }

        const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
        const openChargesUrl = modalEl.getAttribute("data-open-charges-url") || "/Schedule/StudentOpenCharges";
        const searchInput = document.getElementById("cpStudentSearch");
        const studentSelect = document.getElementById("cpStudentSelect");
        const summaryCard = document.getElementById("cpBalanceSummaryCard");
        const currentDebtText = document.getElementById("cpCurrentDebtText");
        const previewRemainingText = document.getElementById("cpPreviewRemainingText");
        const noDebtInfo = document.getElementById("cpNoDebtInfo");
        const amountInput = document.getElementById("cpPaymentAmount");
        const methodSelect = document.getElementById("cpPaymentMethod");
        const noteInput = document.getElementById("cpPaymentNote");
        const clientReqInput = document.getElementById("cpClientRequestId");
        const autoDistributeHidden = document.getElementById("cpAutoDistributeHidden");
        const advancedSection = document.getElementById("cpAdvancedSection");
        const manualModeToggle = document.getElementById("cpManualModeToggle");
        const manualChargesWrapper = document.getElementById("cpManualChargesWrapper");
        const manualChargesBody = document.getElementById("cpManualChargesBody");
        const errorAlertEl = document.getElementById("cpErrorAlert");
        const submitBtn = document.getElementById("cpSubmitBtn");

        const allStudentOptions = Array.from(studentSelect.options).map(function (opt) {
            return { value: opt.value, text: opt.text };
        });

        let currentOpenBalance = 0;
        let currentOpenCharges = [];
        let isSubmitting = false;

        function clearError() {
            errorAlertEl.textContent = "";
            errorAlertEl.classList.add("d-none");
        }

        function showError(message) {
            errorAlertEl.textContent = message;
            errorAlertEl.classList.remove("d-none");
        }

        function updateRemainingPreview() {
            const parsed = parseTurkishCurrencyJs(amountInput.value);
            if (parsed === null) {
                previewRemainingText.textContent = formatTrCurrency(currentOpenBalance);
                previewRemainingText.className = "h5 fw-bold text-muted mb-0";
                return;
            }

            if (parsed > currentOpenBalance) {
                const excess = Math.round((parsed - currentOpenBalance) * 100) / 100;
                previewRemainingText.textContent = "Açık borcu aşıyor (+" + formatTrCurrency(excess) + ")";
                previewRemainingText.className = "h6 fw-bold text-danger mb-0";
                return;
            }

            const remaining = Math.max(0, Math.round((currentOpenBalance - parsed) * 100) / 100);
            previewRemainingText.textContent = formatTrCurrency(remaining);
            previewRemainingText.className = remaining === 0
                ? "h5 fw-bold text-success mb-0"
                : "h5 fw-bold text-primary mb-0";
        }

        function renderManualChargesTable() {
            manualChargesBody.innerHTML = "";
            currentOpenCharges.forEach(function (item, idx) {
                const tr = document.createElement("tr");
                tr.innerHTML =
                    '<td>' +
                    '<input type="hidden" name="Allocations[' + idx + '].LessonChargeId" value="' + item.lessonChargeId + '" />' +
                    '<input type="checkbox" class="form-check-input" name="Allocations[' + idx + '].IsSelected" value="true" checked />' +
                    '</td>' +
                    '<td class="small"><div class="fw-semibold">' + item.lessonDate + ' • ' + item.subjectName + '</div><div class="text-muted">' + item.timeRangeText + '</div></td>' +
                    '<td class="text-end small fw-semibold text-danger">' + item.remainingBalanceFormatted + ' ₺</td>' +
                    '<td><input type="text" inputmode="decimal" name="Allocations[' + idx + '].AllocatedAmount" value="' + item.remainingBalanceFormatted + '" class="form-control form-control-sm" autocomplete="off" /></td>';
                manualChargesBody.appendChild(tr);
            });
        }

        async function loadStudentOpenCharges(studentId) {
            clearError();
            currentOpenBalance = 0;
            currentOpenCharges = [];
            manualChargesBody.innerHTML = "";

            if (!studentId) {
                summaryCard.classList.add("d-none");
                advancedSection.classList.add("d-none");
                amountInput.value = "";
                return;
            }

            try {
                const res = await fetch(openChargesUrl + "?studentId=" + encodeURIComponent(studentId), {
                    headers: { "X-Requested-With": "XMLHttpRequest" }
                });
                const data = await res.json();
                if (!res.ok || !data || !data.succeeded) {
                    showError((data && data.errors && data.errors[0]) || "Öğrenci borç bilgileri yüklenemedi.");
                    summaryCard.classList.add("d-none");
                    advancedSection.classList.add("d-none");
                    return;
                }

                currentOpenBalance = Number(data.totalRemainingBalance) || 0;
                currentOpenCharges = Array.isArray(data.openCharges) ? data.openCharges : [];

                summaryCard.classList.remove("d-none");
                currentDebtText.textContent = data.totalRemainingBalanceFormatted + " ₺";

                if (currentOpenBalance <= 0) {
                    noDebtInfo.classList.remove("d-none");
                    advancedSection.classList.add("d-none");
                    amountInput.value = "";
                    submitBtn.disabled = true;
                } else {
                    noDebtInfo.classList.add("d-none");
                    amountInput.value = data.totalRemainingBalanceFormatted;
                    submitBtn.disabled = false;

                    if (currentOpenCharges.length > 0) {
                        advancedSection.classList.remove("d-none");
                        renderManualChargesTable();
                    } else {
                        advancedSection.classList.add("d-none");
                    }
                }

                updateRemainingPreview();
            } catch (_err) {
                showError("Öğrenci borç bilgisi alınırken bağlantı hatası oluştu.");
            }
        }

        searchInput.addEventListener("input", function () {
            const term = searchInput.value.trim().toLocaleLowerCase("tr-TR");
            const currentVal = studentSelect.value;
            studentSelect.innerHTML = "";

            allStudentOptions.forEach(function (opt) {
                if (!opt.value || opt.text.toLocaleLowerCase("tr-TR").includes(term)) {
                    const optionEl = document.createElement("option");
                    optionEl.value = opt.value;
                    optionEl.textContent = opt.text;
                    if (opt.value === currentVal) {
                        optionEl.selected = true;
                    }
                    studentSelect.appendChild(optionEl);
                }
            });
        });

        studentSelect.addEventListener("change", function () {
            loadStudentOpenCharges(studentSelect.value);
        });

        amountInput.addEventListener("input", function () {
            clearError();
            updateRemainingPreview();
        });

        manualModeToggle.addEventListener("change", function () {
            const isManual = manualModeToggle.checked;
            autoDistributeHidden.value = isManual ? "false" : "true";
            if (isManual) {
                manualChargesWrapper.classList.remove("d-none");
            } else {
                manualChargesWrapper.classList.add("d-none");
            }
        });

        document.addEventListener("click", function (event) {
            const trigger = event.target.closest("[data-odys-collect-payment-trigger]");
            if (!trigger) {
                return;
            }

            event.preventDefault();
            clearError();
            clientReqInput.value = generateRequestId();
            searchInput.value = "";
            methodSelect.value = "Cash";
            noteInput.value = "";
            manualModeToggle.checked = false;
            autoDistributeHidden.value = "true";
            manualChargesWrapper.classList.add("d-none");
            advancedSection.open = false;

            const preselectedStudentId = trigger.getAttribute("data-student-id") || "";
            studentSelect.value = preselectedStudentId;
            if (preselectedStudentId) {
                loadStudentOpenCharges(preselectedStudentId);
            } else {
                summaryCard.classList.add("d-none");
                advancedSection.classList.add("d-none");
                amountInput.value = "";
                submitBtn.disabled = false;
            }

            modal.show();
        });

        formEl.addEventListener("submit", async function (event) {
            event.preventDefault();
            if (isSubmitting) {
                return;
            }

            clearError();

            if (!studentSelect.value) {
                showError("Lütfen ödeme alınacak öğrenciyi seçiniz.");
                studentSelect.focus();
                return;
            }

            const parsed = parseTurkishCurrencyJs(amountInput.value);
            if (parsed === null || parsed <= 0) {
                showError("Lütfen 0'dan büyük geçerli bir ödeme tutarı giriniz (örn: 600, 1400,50 veya 1.400,00).");
                amountInput.focus();
                return;
            }

            isSubmitting = true;
            submitBtn.disabled = true;
            const originalText = submitBtn.textContent;
            submitBtn.textContent = "Kaydediliyor...";

            try {
                const formData = new FormData(formEl);
                if (!manualModeToggle.checked) {
                    // FIFO modunda manuel satır inputlarını gönderme; tüm açık borçlara en eskiden başlayarak dağıt
                    Array.from(formData.keys()).forEach(function (key) {
                        if (key.startsWith("Allocations[")) {
                            formData.delete(key);
                        }
                    });
                }

                const response = await fetch(formEl.action, {
                    method: "POST",
                    body: formData,
                    headers: { "X-Requested-With": "XMLHttpRequest" }
                });

                const data = await response.json().catch(function () { return null; });
                if (!response.ok || !data || !data.succeeded) {
                    const errMsg = (data && Array.isArray(data.errors) && data.errors.length > 0)
                        ? data.errors.join(" ")
                        : "Tahsilat kaydedilirken bir hata oluştu.";
                    showError(errMsg);
                    // Hata durumunda yeni bir denemeye izin ver (yeni istek kimliği üret)
                    clientReqInput.value = generateRequestId();
                    return;
                }

                modal.hide();
                window.location.reload();
            } catch (_err) {
                showError("Sunucuya bağlanılamadı. Lütfen tekrar deneyiniz.");
            } finally {
                isSubmitting = false;
                submitBtn.disabled = false;
                submitBtn.textContent = originalText;
            }
        });
    }

    function initCorrectPaymentModal() {
        const modalEl = document.getElementById("odysCorrectPaymentModal");
        const formEl = document.getElementById("odysCorrectPaymentForm");
        if (!modalEl || !formEl || typeof bootstrap === "undefined") {
            return;
        }

        const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
        const previewUrl = modalEl.getAttribute("data-preview-url") || "/Schedule/PaymentCorrectionPreview";
        const errorAlertEl = document.getElementById("corrErrorAlert");
        const loadingStateEl = document.getElementById("corrLoadingState");
        const formContentEl = document.getElementById("corrFormContent");
        const subtitleEl = document.getElementById("corrPaymentSubtitle");
        const paymentIdInput = document.getElementById("corrPaymentId");
        const studentNameEl = document.getElementById("corrStudentName");
        const paymentDateEl = document.getElementById("corrPaymentDate");
        const currentAmountEl = document.getElementById("corrCurrentAmount");
        const maxSafeAmountEl = document.getElementById("corrMaxSafeAmount");
        const subsequentWarningEl = document.getElementById("corrSubsequentWarning");
        const subsequentWarningTextEl = document.getElementById("corrSubsequentWarningText");
        const newAmountInput = document.getElementById("corrNewAmount");
        const newMethodSelect = document.getElementById("corrNewMethod");
        const currentStudentDebtEl = document.getElementById("corrCurrentStudentDebt");
        const projectedStudentDebtEl = document.getElementById("corrProjectedStudentDebt");
        const reasonInput = document.getElementById("corrReason");
        const newNoteInput = document.getElementById("corrNewNote");
        const submitBtn = document.getElementById("corrSubmitBtn");

        let previewData = null;
        let isSubmitting = false;

        function clearError() {
            errorAlertEl.textContent = "";
            errorAlertEl.classList.add("d-none");
        }

        function showError(message) {
            errorAlertEl.textContent = message;
            errorAlertEl.classList.remove("d-none");
        }

        function updateProjectedBalancePreview() {
            if (!previewData) {
                projectedStudentDebtEl.textContent = "—";
                projectedStudentDebtEl.className = "h6 fw-bold text-muted mb-0";
                return;
            }

            const parsed = parseTurkishCurrencyJs(newAmountInput.value);
            if (parsed === null || parsed <= 0) {
                projectedStudentDebtEl.textContent = "Geçerli tutar giriniz";
                projectedStudentDebtEl.className = "h6 fw-bold text-muted mb-0";
                return;
            }

            const projectedTotalPaid = Math.round((previewData.studentOtherActivePaymentsTotal + parsed) * 100) / 100;
            if (projectedTotalPaid > previewData.studentTotalAccrued) {
                const excess = Math.round((projectedTotalPaid - previewData.studentTotalAccrued) * 100) / 100;
                projectedStudentDebtEl.textContent = "Fazla tahsilat (+" + formatTrCurrency(excess) + ")";
                projectedStudentDebtEl.className = "h6 fw-bold text-danger mb-0";
                return;
            }

            if (parsed > previewData.maxSafeCorrectableAmount) {
                projectedStudentDebtEl.textContent = "Maksimum güvenli tutarı aşıyor (" + previewData.maxSafeCorrectableAmountFormatted + " ₺)";
                projectedStudentDebtEl.className = "h6 fw-bold text-danger mb-0";
                return;
            }

            const newRemaining = Math.max(0, Math.round((previewData.studentTotalAccrued - projectedTotalPaid) * 100) / 100);
            projectedStudentDebtEl.textContent = formatTrCurrency(newRemaining);
            projectedStudentDebtEl.className = newRemaining === 0
                ? "h6 fw-bold text-success mb-0"
                : "h6 fw-bold text-primary mb-0";
        }

        newAmountInput.addEventListener("input", function () {
            clearError();
            updateProjectedBalancePreview();
        });

        reasonInput.addEventListener("input", clearError);

        document.addEventListener("click", async function (event) {
            const btn = event.target.closest("[data-odys-correct-payment-btn]");
            if (!btn || btn.disabled) {
                return;
            }

            event.preventDefault();
            const paymentId = btn.getAttribute("data-payment-id");
            if (!paymentId) {
                return;
            }

            clearError();
            previewData = null;
            paymentIdInput.value = paymentId;
            reasonInput.value = "";
            subtitleEl.textContent = "Tahsilat #" + paymentId;
            subsequentWarningEl.classList.add("d-none");
            formContentEl.classList.add("d-none");
            loadingStateEl.classList.remove("d-none");
            submitBtn.disabled = true;

            modal.show();

            try {
                const res = await fetch(previewUrl + "?id=" + encodeURIComponent(paymentId), {
                    headers: { "X-Requested-With": "XMLHttpRequest" }
                });
                const data = await res.json().catch(function () { return null; });

                loadingStateEl.classList.add("d-none");

                if (!res.ok || !data || !data.succeeded) {
                    showError((data && data.errors && data.errors[0]) || "Ödeme düzeltme bilgileri yüklenemedi.");
                    return;
                }

                previewData = data;
                studentNameEl.textContent = data.studentFullName;
                paymentDateEl.textContent = data.receivedAtText;
                currentAmountEl.textContent = data.currentAmountFormatted + " ₺";
                maxSafeAmountEl.textContent = data.maxSafeCorrectableAmountFormatted + " ₺";
                currentStudentDebtEl.textContent = data.studentCurrentRemainingDebtFormatted + " ₺";
                newAmountInput.value = data.currentAmountFormatted;
                newMethodSelect.value = data.currentMethod || "Cash";
                newNoteInput.value = data.currentNote || "";

                if (data.hasSubsequentPayments) {
                    subsequentWarningTextEl.textContent =
                        "Bu ödemeden sonra " + data.subsequentActivePaymentsCount + " aktif ödeme kaydı bulunuyor. " +
                        "Sonraki ödemelerin gerçek tutar, tarih ve yöntemleri değiştirilmeyecek; yalnızca tarihsel bakiye sütunları (Ödeme Öncesi / Sonrası) güncel tutara göre yeniden hesaplanacaktır.";
                    subsequentWarningEl.classList.remove("d-none");
                } else {
                    subsequentWarningEl.classList.add("d-none");
                }

                formContentEl.classList.remove("d-none");
                submitBtn.disabled = false;
                updateProjectedBalancePreview();
            } catch (_err) {
                loadingStateEl.classList.add("d-none");
                showError("Ödeme bilgileri alınırken bağlantı hatası oluştu.");
            }
        });

        formEl.addEventListener("submit", async function (event) {
            event.preventDefault();
            if (isSubmitting || !previewData) {
                return;
            }

            clearError();

            const parsed = parseTurkishCurrencyJs(newAmountInput.value);
            if (parsed === null || parsed <= 0) {
                showError("Lütfen 0'dan büyük geçerli bir düzeltme tutarı giriniz (örn: 600, 1400,50 veya 1.400,00).");
                newAmountInput.focus();
                return;
            }

            const reason = reasonInput.value.trim();
            if (reason.length < 3) {
                showError("Düzeltme nedeni zorunludur ve en az 3 karakter olmalıdır.");
                reasonInput.focus();
                return;
            }

            isSubmitting = true;
            submitBtn.disabled = true;
            const originalText = submitBtn.textContent;
            submitBtn.textContent = "Kaydediliyor...";

            try {
                const formData = new FormData(formEl);
                const response = await fetch(formEl.action, {
                    method: "POST",
                    body: formData,
                    headers: { "X-Requested-With": "XMLHttpRequest" }
                });

                const data = await response.json().catch(function () { return null; });
                if (!response.ok || !data || !data.succeeded) {
                    const errMsg = (data && Array.isArray(data.errors) && data.errors.length > 0)
                        ? data.errors.join(" ")
                        : "Ödeme düzeltme işlemi kaydedilemedi.";
                    showError(errMsg);
                    return;
                }

                modal.hide();
                window.location.reload();
            } catch (_err) {
                showError("Sunucuya bağlanılamadı. Lütfen tekrar deneyiniz.");
            } finally {
                isSubmitting = false;
                submitBtn.disabled = false;
                submitBtn.textContent = originalText;
            }
        });
    }

    function initAll() {
        initAttendancePaymentModal();
        initPaymentsEditModeToggle();
        initCollectPaymentModal();
        initCorrectPaymentModal();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initAll);
    } else {
        initAll();
    }
})();
