"""Rebuild the tables for the selected sample."""

from . import audit, detail, filters, mixed, report, runners, study
from .build import log


def run():
    samples = study.load_all()
    study.check(samples)
    main = study.mainset(samples)
    study.comparison(main)
    study.other(samples)
    runners.evaluate(main, list(runners.plans()))
    filters.compare(main)
    mixed.mixed(main)
    audit.audit(main)
    detail.detail(main)
    report.make()
    log("Main tables regenerated after excluding the two disputed dates before signal generation.")


if __name__ == "__main__":
    run()
