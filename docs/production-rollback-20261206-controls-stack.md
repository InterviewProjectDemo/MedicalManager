# Production rollback — controls window stacking, 6 December 2026

Taken before the deploy that lifts the nav above the page while Custom Controls is open. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the home chart showing through the controls window.

| | |
| --- | --- |
| Date | 2026-12-06 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/d494b086be5946eaae4941b759f3e374` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261206-pre-controls-stack` |
| Image digest | `sha256:03c8540b13a461598e6caa67fad691ef2324e0cbb617722477612bbbac15918a` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `10e6db3` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261206-pre-controls-stack"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Confirm the new running task is HEALTHY and its image digest is `sha256:03c8540b13a461598e6caa67fad691ef2324e0cbb617722477612bbbac15918a`.

The feature commit message is "Keep the controls window above the home page so the chart cannot show through it." To return the git branch to the code that was in production before this deploy, check out `c6900d3`. Leave the backup image in ECR either way. The older images `backup-20261206-pre-circuit-fix`, `backup-20261206-pre-click-lock`, and `backup-20261128-pre-mobile-media` are unchanged.
